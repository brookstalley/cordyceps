using System;
using System.Collections.Generic;
using Grasshopper.Kernel;
using Grasshopper.Kernel.Data;
using Grasshopper.Kernel.Types;

namespace Cordyceps.Core.DataTrees
{
    /// <summary>
    /// Host adapter from a Grasshopper data tree to host-free forms: its shape as a
    /// <see cref="TreeBranch"/> list and its contents as <see cref="PortValues"/>. The one reader
    /// behind every <c>gh_inspect</c> action that reports on data, so they cannot disagree about it.
    /// Not linked into the test project (it needs Grasshopper types); what is shown of the values is
    /// decided in <see cref="ValuePreview"/>. Call on the UI thread only.
    /// </summary>
    public static class DataTreeReader
    {
        public static List<TreeBranch> ReadBranches(IGH_Structure data)
        {
            var branches = new List<TreeBranch>(data.PathCount);
            for (int b = 0; b < data.PathCount; b++)
            {
                var list = data.get_Branch(b);
                int nulls = 0, invalid = 0;
                foreach (var item in list)
                {
                    if (item == null) nulls++;
                    else if (item is IGH_Goo goo && !goo.IsValid) invalid++;
                }
                branches.Add(new TreeBranch(data.get_Path(b).Indices, list.Count, nulls, invalid));
            }
            return branches;
        }

        /// <summary>
        /// The values <paramref name="port"/> holds from the last solution (not forced), in branch
        /// order. The items are read lazily: use them before leaving the UI-thread call.
        /// </summary>
        public static PortValues ReadValues(IGH_Param port)
        {
            if (port == null) throw new ArgumentNullException(nameof(port));
            var data = port.VolatileData;
            return new PortValues(port.VolatileDataCount, data.PathCount, data.AllData(true));
        }
    }
}
