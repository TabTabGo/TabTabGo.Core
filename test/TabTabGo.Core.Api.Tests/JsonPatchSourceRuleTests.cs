using System.Text.RegularExpressions;

namespace TabTabGo.Core.Api.Tests;

/// <summary>
/// Build-time rule (spec rev 9, T-13): no source file applies a patch with <c>ApplyTo(target, errorCallback)</c>. Newer JsonPatch versions
/// (10.0.16, 11.0.1 and later) stop that overload at the first reported error; Core needs every operation to run, so it passes an adapter explicitly.
/// </summary>
public partial class JsonPatchSourceRuleTests
{
    [GeneratedRegex(@"^\s*\w*(error|callback)\w*\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex CallbackVariable();

    [Fact]
    public void NoSourceCallsTheCallbackOnlyApplyTo()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root != null && !File.Exists(Path.Combine(root.FullName, "TabTabGo.Core.sln")))
        {
            root = root.Parent;
        }

        Assert.NotNull(root);
        var offenders = new List<string>();
        foreach (var file in Directory.EnumerateFiles(Path.Combine(root.FullName, "src"), "*.cs", SearchOption.AllDirectories)
                     .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")))
        {
            var text = File.ReadAllText(file);
            foreach (Match call in Regex.Matches(text, @"\.ApplyTo\("))
            {
                var arguments = Arguments(text, call.Index + call.Length);
                if (arguments.Count == 2 && (arguments[1].Contains("=>") || CallbackVariable().IsMatch(arguments[1])))
                {
                    offenders.Add(Path.GetRelativePath(root.FullName, file) + ":" + (text[..call.Index].Count(c => c == '\n') + 1));
                }
            }
        }

        Assert.True(offenders.Count == 0, "ApplyTo(target, callback) found; pass new ObjectAdapter(document.ContractResolver, callback): " + string.Join(", ", offenders));
    }

    // the top-level, comma-separated arguments of the call whose opening parenthesis is just before <paramref name="start"/>
    private static List<string> Arguments(string text, int start)
    {
        var result = new List<string>();
        var depth = 1;
        var current = start;
        for (var i = start; i < text.Length && depth > 0; i++)
        {
            switch (text[i])
            {
                case '(' or '[' or '{':
                    depth++;
                    break;
                case ')' or ']' or '}':
                    depth--;
                    if (depth == 0)
                    {
                        result.Add(text[current..i]);
                    }

                    break;
                case ',' when depth == 1:
                    result.Add(text[current..i]);
                    current = i + 1;
                    break;
            }
        }

        return result;
    }
}
