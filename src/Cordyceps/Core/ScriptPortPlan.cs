using System;
using System.Collections.Generic;
using System.Linq;

namespace Cordyceps.Core
{
    /// <summary>
    /// A script component as the port plan sees it: what it is, whether its ports can change, and
    /// every port it has now. The outputs include the built-in leading one; skipping it is the
    /// plan's rule, not the reader's.
    /// </summary>
    public sealed class ScriptPortSurface
    {
        /// <param name="componentTypeName">The component's .NET type name.</param>
        /// <param name="canVary">True when the component can add and remove ports.</param>
        /// <param name="inputs">Every input as name and access, the access being the name of its <c>GH_ParamAccess</c> member.</param>
        /// <param name="outputs">Every output name, the built-in leading output included.</param>
        public ScriptPortSurface(string componentTypeName, bool canVary,
            IReadOnlyList<(string Name, string Access)> inputs, IReadOnlyList<string> outputs)
        {
            ComponentTypeName = componentTypeName;
            CanVary = canVary;
            Inputs = inputs ?? throw new ArgumentNullException(nameof(inputs));
            Outputs = outputs ?? throw new ArgumentNullException(nameof(outputs));
        }

        public string ComponentTypeName { get; }
        public bool CanVary { get; }
        public IReadOnlyList<(string Name, string Access)> Inputs { get; }
        public IReadOnlyList<string> Outputs { get; }

        /// <summary>True when <paramref name="other"/> has the same ports, by name and in order.</summary>
        public bool HasSamePorts(ScriptPortSurface other) =>
            other != null
            && Inputs.Select(p => p.Name).SequenceEqual(other.Inputs.Select(p => p.Name), StringComparer.Ordinal)
            && Outputs.SequenceEqual(other.Outputs, StringComparer.Ordinal);
    }

    /// <summary>Which half of a <c>gh_script</c> call decides the component's ports.</summary>
    public enum ScriptPortRoute
    {
        /// <summary>The call gives neither code nor a side, so it changes nothing.</summary>
        None,

        /// <summary>The code decides: the ports its <c>RunScript</c> signature declares, if it has one.</summary>
        Source,

        /// <summary>The <c>inputs</c>/<c>outputs</c> given decide; code given with them does not.</summary>
        Parameters,

        /// <summary>A side was given for a component that cannot vary its ports, so the call is refused whole.</summary>
        ParametersRefused
    }

    /// <summary>The sync of one side of a component's ports to a list of names.</summary>
    public sealed class ScriptPortSide
    {
        internal ScriptPortSide(IReadOnlyList<string> existing, IReadOnlyList<string> target, int firstIndex)
        {
            Existing = existing;
            Target = target;
            FirstIndex = firstIndex;
            Sync = ParamSyncPlan.Compute(existing, target);
        }

        /// <summary>The names the side has now, past any built-in port.</summary>
        public IReadOnlyList<string> Existing { get; }

        /// <summary>The names the side ends with, past any built-in port.</summary>
        public IReadOnlyList<string> Target { get; }

        /// <summary>
        /// The component's index of the first port the sync may touch. Add it to an index in
        /// <see cref="Sync"/> to get an index in the component's own port list.
        /// </summary>
        public int FirstIndex { get; }

        /// <summary>The ports to keep, remove and insert, counted from <see cref="FirstIndex"/>.</summary>
        public ParamSyncPlan Sync { get; }

        /// <summary>True when the sync moves a port.</summary>
        public bool Changes => !Sync.IsNoOp;
    }

    /// <summary>
    /// What one <c>gh_script</c> <c>set</c> or <c>configure</c> will do to a script component, decided
    /// once before anything changes: which half of the call decides the ports, the sync of each
    /// side, the ports that go, and whether anything changes at all.
    /// </summary>
    /// <remarks>
    /// <para>The tool asks this value whether the call removes a port (which refuses a default
    /// nickname), whether it changes nothing (which records no undo step), what to execute and what
    /// to report. A second reading of the route or of the ports could disagree with the first, and
    /// then a call could cut wires that its check said it would keep.</para>
    /// <para>Host-free: the tool reads the component into a <see cref="ScriptPortSurface"/> and
    /// executes the sides.</para>
    /// </remarks>
    public sealed class ScriptPortPlan
    {
        /// <summary>
        /// How many leading outputs belong to the component and not to the script. A script
        /// component's output 0 is its built-in <c>out</c> port, which no signature declares and no
        /// <c>outputs</c> list names, so a sync that counted it would remove or rename it.
        /// </summary>
        public const int BuiltInOutputs = 1;

        private readonly SignatureSync _signature;
        private readonly IReadOnlyList<ScriptParamDef> _inputDefs;
        private readonly IReadOnlyList<ScriptParamDef> _outputDefs;

        private ScriptPortPlan(ScriptPortRoute route, ScriptPortSurface surface, string finalSource,
            ScriptPortSide inputs = null, ScriptPortSide outputs = null, PortRemoval removal = null,
            SignatureSync signature = null,
            IReadOnlyList<ScriptParamDef> inputDefs = null, IReadOnlyList<ScriptParamDef> outputDefs = null)
        {
            Route = route;
            Surface = surface;
            FinalSource = finalSource;
            Inputs = inputs;
            Outputs = outputs;
            Removal = removal ?? PortRemoval.None;
            _signature = signature;
            _inputDefs = inputDefs;
            _outputDefs = outputDefs;
        }

        public ScriptPortRoute Route { get; }

        /// <summary>The component the plan was computed from.</summary>
        public ScriptPortSurface Surface { get; }

        /// <summary>The source the call stores, its language line kept, or null when it stores none.</summary>
        public string FinalSource { get; }

        /// <summary>The input side's sync, or null when the call leaves the inputs alone.</summary>
        public ScriptPortSide Inputs { get; }

        /// <summary>The output side's sync, or null when the call leaves the outputs alone.</summary>
        public ScriptPortSide Outputs { get; }

        /// <summary>The existing ports the call removes, with every wire on them.</summary>
        public PortRemoval Removal { get; }

        /// <summary>True when the call does anything to the component.</summary>
        public bool Applies => Route == ScriptPortRoute.Source || Route == ScriptPortRoute.Parameters;

        /// <summary>True when the call applies an <c>inputs</c> or <c>outputs</c> list.</summary>
        public bool AppliesParameters => Route == ScriptPortRoute.Parameters;

        /// <summary>True when the call stores source.</summary>
        public bool WritesSource => Applies && FinalSource != null;

        /// <summary>True when the call adds or removes a port.</summary>
        public bool ChangesPorts => (Inputs?.Changes ?? false) || (Outputs?.Changes ?? false);

        /// <summary>
        /// The plan of a call whose code decides the ports: <c>set</c>, and <c>configure</c> with only
        /// <c>code</c>. The sides are null when the component cannot vary its ports or the code
        /// declares none (<see cref="ScriptSignature.Parse"/>).
        /// </summary>
        /// <param name="finalSource">The source as it will be stored, which is what decides its language.</param>
        public static ScriptPortPlan ForSource(ScriptPortSurface surface, string finalSource)
        {
            if (surface == null) throw new ArgumentNullException(nameof(surface));

            var signature = surface.CanVary
                ? SignatureSync.For(surface.ComponentTypeName, finalSource, InputNames(surface), ScriptOutputs(surface))
                : null;
            if (signature == null)
                return new ScriptPortPlan(ScriptPortRoute.Source, surface, finalSource);

            return new ScriptPortPlan(ScriptPortRoute.Source, surface, finalSource,
                InputSide(surface, signature.Inputs), OutputSide(surface, signature.Outputs),
                PortRemoval.ForSourceSync(signature), signature);
        }

        /// <summary>
        /// The plan of a <c>configure</c>. A side that is given decides the ports, whatever
        /// signature the code declares; with no side, the code does.
        /// </summary>
        /// <param name="inputDefs">The requested inputs, or null when the side is left alone. Empty clears it.</param>
        /// <param name="outputDefs">The requested outputs, or null when the side is left alone. Empty clears it.</param>
        /// <param name="finalSource">The source as it will be stored, or null when the call gives no code.</param>
        public static ScriptPortPlan ForConfigure(ScriptPortSurface surface,
            IReadOnlyList<ScriptParamDef> inputDefs, IReadOnlyList<ScriptParamDef> outputDefs, string finalSource)
        {
            if (surface == null) throw new ArgumentNullException(nameof(surface));

            if (inputDefs == null && outputDefs == null)
                return finalSource == null
                    ? new ScriptPortPlan(ScriptPortRoute.None, surface, null)
                    : ForSource(surface, finalSource);

            if (!surface.CanVary)
                return new ScriptPortPlan(ScriptPortRoute.ParametersRefused, surface, finalSource);

            var inputs = inputDefs == null ? null : InputSide(surface, Names(inputDefs));
            var outputs = outputDefs == null ? null : OutputSide(surface, Names(outputDefs));
            return new ScriptPortPlan(ScriptPortRoute.Parameters, surface, finalSource, inputs, outputs,
                PortRemoval.ForSync(InputNames(surface), inputs?.Target, ScriptOutputs(surface), outputs?.Target),
                inputDefs: inputDefs, outputDefs: outputDefs);
        }

        /// <summary>
        /// True when the call asks for exactly what the component already has, so there is nothing
        /// to record. A call that asks for nothing, or that is refused, is not one of these.
        /// </summary>
        /// <param name="storedSource">The source the component stores now, or null when it cannot be read.</param>
        public bool ChangesNothing(string storedSource)
        {
            switch (Route)
            {
                case ScriptPortRoute.Source:
                    return NoChange.ScriptSourceSync(storedSource, FinalSource, _signature);
                case ScriptPortRoute.Parameters:
                    return NoChange.ScriptParameters(Surface.Inputs, ScriptOutputs(Surface),
                        _inputDefs, _outputDefs, storedSource, FinalSource);
                default:
                    return false;
            }
        }

        /// <summary>The <c>message</c> of a <c>configure</c> that ran this plan and left the component with these port counts.</summary>
        public string ConfigureMessage(int inputCount, int outputCount)
        {
            switch (Route)
            {
                case ScriptPortRoute.Parameters:
                    return $"Parameters configured ({inputCount} inputs, {outputCount} outputs){(WritesSource ? ", source set" : "")}";
                case ScriptPortRoute.Source:
                    return $"Source set ({inputCount} inputs, {outputCount} outputs)";
                default:
                    return "No configuration applied. Provide 'code' and/or 'inputs'/'outputs' parameters.";
            }
        }

        private static ScriptPortSide InputSide(ScriptPortSurface surface, IReadOnlyList<string> target) =>
            new ScriptPortSide(InputNames(surface), target, firstIndex: 0);

        private static ScriptPortSide OutputSide(ScriptPortSurface surface, IReadOnlyList<string> target) =>
            new ScriptPortSide(ScriptOutputs(surface), target, firstIndex: BuiltInOutputs);

        private static List<string> InputNames(ScriptPortSurface surface) =>
            surface.Inputs.Select(p => p.Name).ToList();

        private static List<string> ScriptOutputs(ScriptPortSurface surface) =>
            surface.Outputs.Skip(BuiltInOutputs).ToList();

        private static List<string> Names(IReadOnlyList<ScriptParamDef> defs) =>
            defs.Select(d => d.Name).ToList();
    }
}
