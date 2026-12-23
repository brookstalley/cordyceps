using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using Cordyceps.Core;
using Cordyceps.Core.Canvas;
using Grasshopper;
using Grasshopper.GUI.Canvas;
using Grasshopper.Kernel;
using Newtonsoft.Json;
using Rhino;
using Rhino.Display;

#pragma warning disable CA1416

namespace Cordyceps.Tools.Unified
{
    public partial class GhDocumentTool
    {
        #region Capture Actions

        private string ActionCaptureCanvas(string path, bool fit, int padding)
        {
            return _context.ExecuteOnUiThread(() =>
            {
                if (!_context.TryGetActiveCanvas(out var canvas, out var canvasError))
                    return ResponseHelpers.ErrorResponse(canvasError);

                var doc = canvas.Document;
                if (doc == null)
                    return ResponseHelpers.ErrorResponse(DocumentRefusal.NoDocument);

                var actualPath = path ?? GetTempImagePath("canvas", ".png");

                try
                {
                    EnsureDirectory(actualPath);
                    var format = GetImageFormat(actualPath);
                    if (format == null)
                        return ResponseHelpers.ErrorResponse("Unsupported format. Use .png, .jpg, .bmp");

                    Bitmap bitmap;
                    var unread = new UnreadObjects();
                    if (fit && doc.ObjectCount > 0)
                    {
                        var bounds = LayoutView.Extent(ToolHelpers.PlacedObjects(doc, unread, includeGroups: true), padding, unread);
                        ToolHelpers.LogReadFailures(unread.Failures);
                        bitmap = bounds.HasValue ? CaptureCanvasRegion(canvas, bounds.Value) : canvas.GetCanvasScreenBuffer(GH_CanvasMode.Export);
                    }
                    else
                    {
                        bitmap = canvas.GetCanvasScreenBuffer(GH_CanvasMode.Export);
                        if (bitmap != null && IsBlackImage(bitmap))
                        {
                            bitmap.Dispose();
                            bitmap = null;
                        }
                    }

                    if (bitmap == null)
                        return ResponseHelpers.ErrorResponse("Canvas capture returned black image. Ensure the Grasshopper window is visible and not minimized.");

                    // try/finally so the bitmap is disposed even when Save throws (the outer
                    // catch turns that into an error response).
                    try
                    {
                        if (!_context.TryCheckPin(out var movedError))
                            return ResponseHelpers.ErrorResponse(movedError);

                        bitmap.Save(actualPath, format);
                        var result = new Dictionary<string, object>
                        {
                            ["success"] = true,
                            ["filePath"] = actualPath,
                            ["width"] = bitmap.Width,
                            ["height"] = bitmap.Height,
                            ["hint"] = "Use Read tool to view image"
                        };
                        var unreadText = unread.Text("the picture may leave them out", inStatus: false);
                        if (unreadText != null) result["unread"] = unreadText;
                        return JsonConvert.SerializeObject(result);
                    }
                    finally
                    {
                        bitmap.Dispose();
                    }
                }
                catch (Exception ex)
                {
                    return ResponseHelpers.ErrorResponse($"Capture failed: {ex.Message}");
                }
            });
        }

        private string ActionCaptureViewport(string path, string view, int width, int height, bool transparent)
        {
            var sizeError = WholeArguments.AtLeast("width", width, 1, 0, "Leave it out for the viewport's own width.")
                ?? WholeArguments.AtLeast("height", height, 1, 0, "Leave it out for the viewport's own height.");
            if (sizeError != null)
                return ResponseHelpers.ErrorResponse(sizeError);

            return _context.ExecuteOnUiThread(() =>
            {
                // The viewport is Rhino's, but what an agent reads in the picture is the focused
                // definition's preview, so a pin to another definition refuses it.
                if (!_context.TryCheckPin(out var pinError))
                    return ResponseHelpers.ErrorResponse(pinError);

                var rhinoDoc = RhinoDoc.ActiveDoc;
                if (rhinoDoc == null)
                    return ResponseHelpers.ErrorResponse("No active Rhino document");

                var actualPath = path ?? GetTempImagePath("viewport", ".png");

                try
                {
                    EnsureDirectory(actualPath);
                    var format = GetImageFormat(actualPath);
                    if (format == null)
                        return ResponseHelpers.ErrorResponse("Unsupported format. Use .png, .jpg, .bmp");

                    RhinoView targetView = null;
                    if (!string.IsNullOrEmpty(view))
                    {
                        targetView = rhinoDoc.Views.Find(view, false) ??
                            rhinoDoc.Views.FirstOrDefault(v => v.MainViewport.Name.Equals(view, StringComparison.OrdinalIgnoreCase));
                        if (targetView == null)
                        {
                            var avail = string.Join(", ", rhinoDoc.Views.Select(v => v.MainViewport.Name));
                            return ResponseHelpers.ErrorResponse($"View '{view}' not found. Available: {avail}");
                        }
                    }
                    else
                    {
                        targetView = rhinoDoc.Views.ActiveView;
                    }

                    if (targetView == null)
                        return ResponseHelpers.ErrorResponse("No active view");

                    Bitmap bitmap;
                    var displayMode = targetView.ActiveViewport.DisplayMode;
                    bool isRaytraced = displayMode?.EnglishName?.Equals("Raytraced", StringComparison.OrdinalIgnoreCase) ?? false;

                    if (width > 0 || height > 0 || transparent || isRaytraced)
                    {
                        var vc = new ViewCapture
                        {
                            Width = width > 0 ? width : targetView.ActiveViewport.Size.Width,
                            Height = height > 0 ? height : targetView.ActiveViewport.Size.Height,
                            TransparentBackground = transparent
                        };
                        bitmap = vc.CaptureToBitmap(targetView);
                    }
                    else
                    {
                        bitmap = targetView.CaptureToBitmap();
                    }

                    if (bitmap == null)
                        return ResponseHelpers.ErrorResponse("Failed to capture viewport");

                    // try/finally so the bitmap is disposed even when Save throws (the outer
                    // catch turns that into an error response).
                    try
                    {
                        bitmap.Save(actualPath, format);
                        var result = new
                        {
                            success = true,
                            filePath = actualPath,
                            viewName = targetView.MainViewport.Name,
                            width = bitmap.Width,
                            height = bitmap.Height,
                            hint = "Use Read tool to view image"
                        };
                        return JsonConvert.SerializeObject(result);
                    }
                    finally
                    {
                        bitmap.Dispose();
                    }
                }
                catch (Exception ex)
                {
                    return ResponseHelpers.ErrorResponse($"Capture failed: {ex.Message}");
                }
            });
        }

        private string ActionCaptureRegion(string path, double left, double top, double right, double bottom)
        {
            var regionError = CanvasPosition.Refusal(("xMin", left), ("yMin", top), ("xMax", right), ("yMax", bottom),
                ("xMax - xMin", right - left), ("yMax - yMin", bottom - top));
            if (regionError != null)
                return ResponseHelpers.ErrorResponse(regionError);
            float xMin = (float)left, yMin = (float)top, xMax = (float)right, yMax = (float)bottom;

            return _context.ExecuteOnUiThread(() =>
            {
                if (!_context.TryGetActiveCanvas(out var canvas, out var canvasError))
                    return ResponseHelpers.ErrorResponse(canvasError);

                if (xMax <= xMin || yMax <= yMin)
                    return ResponseHelpers.ErrorResponse("Invalid region: xMax > xMin and yMax > yMin required");

                var actualPath = path ?? GetTempImagePath("region", ".png");

                try
                {
                    EnsureDirectory(actualPath);
                    var format = GetImageFormat(actualPath);
                    if (format == null)
                        return ResponseHelpers.ErrorResponse("Unsupported format. Use .png, .jpg, .bmp");

                    var bounds = new RectangleF(xMin, yMin, xMax - xMin, yMax - yMin);
                    var bitmap = CaptureCanvasRegion(canvas, bounds);

                    if (bitmap == null)
                        return ResponseHelpers.ErrorResponse("Region capture returned black image. Ensure the Grasshopper window is visible and not minimized.");

                    // try/finally so the bitmap is disposed even when Save throws (the outer
                    // catch turns that into an error response).
                    try
                    {
                        if (!_context.TryCheckPin(out var movedError))
                            return ResponseHelpers.ErrorResponse(movedError);

                        bitmap.Save(actualPath, format);
                        var result = new
                        {
                            success = true,
                            filePath = actualPath,
                            region = new { xMin, yMin, xMax, yMax },
                            width = bitmap.Width,
                            height = bitmap.Height,
                            hint = "Use Read tool to view image"
                        };
                        return JsonConvert.SerializeObject(result);
                    }
                    finally
                    {
                        bitmap.Dispose();
                    }
                }
                catch (Exception ex)
                {
                    return ResponseHelpers.ErrorResponse($"Capture failed: {ex.Message}");
                }
            });
        }

        private string ActionCaptureViews()
        {
            return _context.ExecuteOnUiThread(() =>
            {
                var rhinoDoc = RhinoDoc.ActiveDoc;
                if (rhinoDoc == null)
                    return ResponseHelpers.ErrorResponse("No active Rhino document");

                var views = rhinoDoc.Views.Select(v => new
                {
                    name = v.MainViewport.Name,
                    isActive = v == rhinoDoc.Views.ActiveView,
                    width = v.ActiveViewport.Size.Width,
                    height = v.ActiveViewport.Size.Height,
                    displayMode = v.ActiveViewport.DisplayMode?.EnglishName ?? "Unknown",
                    projection = v.MainViewport.IsParallelProjection ? "Parallel" : "Perspective"
                }).ToList();

                return JsonConvert.SerializeObject(new { success = true, count = views.Count, views });
            });
        }

        #endregion

        #region Capture Helper Methods

        // Pumps window messages while the canvas repaints, so a tab click can change the focused
        // document in here: callers ask the pin again before using the image.
        private Bitmap CaptureCanvasRegion(GH_Canvas canvas, RectangleF canvasBounds)
        {
            int canvasW = canvas.Width;
            int canvasH = canvas.Height;
            const float marginFactor = 0.9f;
            var center = new PointF(canvasBounds.X + canvasBounds.Width / 2, canvasBounds.Y + canvasBounds.Height / 2);
            float zoom = Math.Min((float)canvasW / canvasBounds.Width, (float)canvasH / canvasBounds.Height) * marginFactor;

            var scaledCenter = new PointF(center.X * zoom, center.Y * zoom);

            canvas.Viewport.Focus(scaledCenter);
            canvas.Viewport.Zoom = zoom;
            canvas.Viewport.ComputeProjection();

            canvas.Invalidate();
            canvas.Refresh();
            Application.DoEvents();
            System.Threading.Thread.Sleep(150);
            canvas.Refresh();
            Application.DoEvents();

            Bitmap buf = canvas.GetCanvasScreenBuffer(GH_CanvasMode.Control);
            if (buf != null && !IsBlackImage(buf))
            {
                var result = new Bitmap(buf);
                buf.Dispose();
                return result;
            }
            buf?.Dispose();

            buf = canvas.GetCanvasScreenBuffer(GH_CanvasMode.Export);
            if (buf != null && !IsBlackImage(buf))
            {
                var result = new Bitmap(buf);
                buf.Dispose();
                return result;
            }
            buf?.Dispose();

            DebugLog.Warn("CaptureCanvasRegion: Both capture modes returned black images");
            return null;
        }

        private static bool IsBlackImage(Bitmap bitmap)
        {
            int sampleSize = Math.Min(10, Math.Min(bitmap.Width, bitmap.Height));
            if (sampleSize < 2) return true;

            int stepX = Math.Max(1, bitmap.Width / sampleSize);
            int stepY = Math.Max(1, bitmap.Height / sampleSize);

            for (int x = stepX; x < bitmap.Width - stepX; x += stepX)
            {
                for (int y = stepY; y < bitmap.Height - stepY; y += stepY)
                {
                    var pixel = bitmap.GetPixel(x, y);
                    if (pixel.R > 10 || pixel.G > 10 || pixel.B > 10)
                        return false;
                }
            }
            return true;
        }

        private static void EnsureDirectory(string path)
        {
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                Directory.CreateDirectory(dir);
        }

        private static ImageFormat GetImageFormat(string path) =>
            Path.GetExtension(path)?.ToLowerInvariant() switch
            {
                ".png" => ImageFormat.Png,
                ".jpg" or ".jpeg" => ImageFormat.Jpeg,
                ".bmp" => ImageFormat.Bmp,
                _ => null
            };

        private static string GetTempImagePath(string prefix, string ext)
        {
            var dir = Path.Combine(Path.GetTempPath(), "Cordyceps");
            Directory.CreateDirectory(dir);
            return Path.Combine(dir, $"{prefix}_{DateTime.Now:yyyyMMdd_HHmmss_fff}{ext}");
        }

        #endregion
    }
}
