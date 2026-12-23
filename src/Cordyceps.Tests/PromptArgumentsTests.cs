using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace Cordyceps.Tests
{
    /// <summary>
    /// A prompt that declares an argument its text never uses asks the caller for something and then
    /// drops it, with nothing to show it was dropped. <c>PromptRegistry</c> cannot be linked here
    /// (it logs through the host), so this reads its source and the templates it names.
    /// </summary>
    public class PromptArgumentsTests
    {
        private static readonly Regex Prompt = new(
            @"new PromptDefinition\s*\{\s*Name = ""(?<name>\w+)"".*?LoadEmbeddedPrompt\(""Knowledge\.Prompts\.(?<file>\w+\.md)""\)",
            RegexOptions.Compiled | RegexOptions.Singleline);

        private static readonly Regex Argument = new(@"new PromptArgument \{ Name = ""(?<name>\w+)""", RegexOptions.Compiled);

        private static readonly Regex Placeholder = new(@"\{(?<name>[a-z]+(_[a-z]+)*)\}", RegexOptions.Compiled);

        private static readonly string Plugin = Path.Combine(RepoRoot(), "src", "Cordyceps");

        private static List<(string Name, string File, HashSet<string> Arguments)> Prompts() =>
            Prompt.Matches(File.ReadAllText(Path.Combine(Plugin, "Prompts", "PromptRegistry.cs")))
                .Select(m => (m.Groups["name"].Value, m.Groups["file"].Value,
                    Argument.Matches(m.Value).Select(a => a.Groups["name"].Value).ToHashSet()))
                .ToList();

        [Fact]
        public void EveryPromptTemplate_IsRead()
        {
            var onDisk = Directory.GetFiles(Path.Combine(Plugin, "Knowledge", "Prompts"), "*.md").Select(Path.GetFileName);

            Assert.Equal(onDisk.OrderBy(f => f), Prompts().Select(p => p.File).OrderBy(f => f));
        }

        [Fact]
        public void APromptsText_UsesExactlyTheArgumentsItDeclares()
        {
            foreach (var (name, file, arguments) in Prompts())
            {
                var text = File.ReadAllText(Path.Combine(Plugin, "Knowledge", "Prompts", file));
                var used = Placeholder.Matches(text).Select(m => m.Groups["name"].Value).ToHashSet();

                Assert.True(arguments.SetEquals(used),
                    $"{name} declares [{string.Join(", ", arguments)}], and {file} uses [{string.Join(", ", used)}]");
            }
        }

        private static string RepoRoot()
        {
            for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
                if (File.Exists(Path.Combine(dir.FullName, "src", "Cordyceps", "Cordyceps.csproj")))
                    return dir.FullName;
            throw new InvalidOperationException($"No src/Cordyceps/Cordyceps.csproj above {AppContext.BaseDirectory}: this test reads the repository's documents.");
        }
    }
}
