using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace Cordyceps.Tests
{
    /// <summary>
    /// The guides and prompt templates are embedded in the plugin and loaded by name. A name that
    /// matches no embedded file does not fail at load: <c>PromptRegistry</c> serves
    /// "Template '…' not found." as the prompt, and <c>ResourceRegistry</c> a "coming soon"
    /// placeholder, which only a live Rhino would show. Neither registry can be linked here (both log
    /// through the host), so this reads their source and the csproj: every name loaded is embedded from
    /// a file that exists, and every markdown file under Knowledge is embedded and loaded.
    /// </summary>
    public class EmbeddedResourceTests
    {
        private static readonly string Plugin = Path.Combine(ToolSource.RepoRoot(), "src", "Cordyceps");

        private static readonly Regex Embedded = new(@"<EmbeddedResource Include=""(?<path>[^""]+)""", RegexOptions.Compiled);
        private static readonly Regex PromptLoad = new(@"LoadEmbeddedPrompt\(""(?<name>[^""]+)""\)", RegexOptions.Compiled);
        private static readonly Regex ResourceLoad = new(@"RegisterEmbeddedResource\(""[^""]+"",\s*""(?<name>[^""]+)""", RegexOptions.Compiled);

        /// <summary>The csproj's embedded files, by the path below the project folder, with '/'.</summary>
        private static List<string> EmbeddedPaths() =>
            Embedded.Matches(File.ReadAllText(Path.Combine(Plugin, "Cordyceps.csproj")))
                .Select(m => m.Groups["path"].Value.Replace('\\', '/')).ToList();

        private static List<string> LoadedNames() =>
            PromptLoad.Matches(File.ReadAllText(Path.Combine(Plugin, "Prompts", "PromptRegistry.cs"))).Select(m => m.Groups["name"].Value)
                .Concat(ResourceLoad.Matches(File.ReadAllText(Path.Combine(Plugin, "Resources", "ResourceRegistry.cs"))).Select(m => m.Groups["name"].Value))
                .ToList();

        /// <summary>
        /// What is wrong between what is embedded and what is loaded. The registries find a resource
        /// by the end of its manifest name (<c>EndsWith</c>, with no dot boundary), which MSBuild makes
        /// from the file's path with dots, so a loaded name must be exactly one embedded file's dotted
        /// path, and the end of no other.
        /// </summary>
        internal static List<string> Mismatches(IReadOnlyList<string> embeddedPaths, IReadOnlyList<string> loaded, Func<string, bool> exists)
        {
            var problems = new List<string>();
            var dotted = embeddedPaths.ToDictionary(p => p.Replace('/', '.'), p => p, StringComparer.Ordinal);

            foreach (var path in embeddedPaths.Where(p => !exists(p)))
                problems.Add($"the csproj embeds {path}, which does not exist");
            foreach (var name in loaded)
            {
                var matches = dotted.Keys.Count(k => k.EndsWith(name, StringComparison.Ordinal));
                if (!dotted.ContainsKey(name))
                    problems.Add($"{name} is loaded, and no embedded file has that name");
                else if (matches > 1)
                    problems.Add($"{name} is loaded, and {matches} embedded files end with that name");
            }
            foreach (var path in embeddedPaths.Where(p => p.EndsWith(".md", StringComparison.Ordinal) && !loaded.Contains(p.Replace('/', '.'))))
                problems.Add($"{path} is embedded, and nothing loads it");
            return problems;
        }

        [Fact]
        public void EveryLoadedName_IsAnEmbeddedFile_AndEveryEmbeddedGuideIsLoaded()
        {
            var loaded = LoadedNames();

            Assert.True(loaded.Any(n => n.StartsWith("Knowledge.PromptTemplates.", StringComparison.Ordinal)),
                "No prompt template is loaded: the pattern no longer matches PromptRegistry.");
            Assert.Empty(Mismatches(EmbeddedPaths(), loaded, p => File.Exists(Path.Combine(Plugin, p))));
        }

        [Fact]
        public void EveryMarkdownFileUnderKnowledge_IsEmbedded()
        {
            var embedded = EmbeddedPaths().ToHashSet(StringComparer.Ordinal);
            var onDisk = Directory.EnumerateFiles(Path.Combine(Plugin, "Knowledge"), "*.md", SearchOption.AllDirectories)
                .Select(f => Path.GetRelativePath(Plugin, f).Replace('\\', '/'));

            var missing = onDisk.Where(f => !embedded.Contains(f)).ToList();
            Assert.True(missing.Count == 0, $"Not embedded, so no registry can serve them: {string.Join(", ", missing)}");
        }

        [Fact]
        public void Mismatches_SeesEachWayARenameCanHalfLand()
        {
            var embedded = new[] { "Knowledge/PromptTemplates/A.md", "Knowledge/Guide.md" };
            bool Exists(string p) => p != "Knowledge/Gone.md";

            Assert.Empty(Mismatches(embedded, new[] { "Knowledge.PromptTemplates.A.md", "Knowledge.Guide.md" }, Exists));
            // The registry still names the old folder.
            Assert.Single(Mismatches(embedded, new[] { "Knowledge.Prompts.A.md", "Knowledge.Guide.md" }, Exists),
                p => p.StartsWith("Knowledge.Prompts.A.md is loaded", StringComparison.Ordinal));
            // The csproj names a file that moved.
            Assert.Contains("the csproj embeds Knowledge/Gone.md, which does not exist",
                Mismatches(new[] { "Knowledge/Gone.md" }, new[] { "Knowledge.Gone.md" }, Exists));
            // A template is embedded and no registry loads it.
            Assert.Contains("Knowledge/PromptTemplates/A.md is embedded, and nothing loads it",
                Mismatches(embedded, new[] { "Knowledge.Guide.md" }, Exists));
            // A name that ends two embedded names would be served whichever comes first.
            Assert.Contains("Knowledge.Guide.md is loaded, and 2 embedded files end with that name",
                Mismatches(new[] { "Knowledge/Guide.md", "Knowledge/Patterns/Knowledge/Guide.md" }, new[] { "Knowledge.Guide.md" }, Exists));
        }
    }
}
