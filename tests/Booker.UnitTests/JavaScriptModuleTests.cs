using System.Diagnostics;
using Booker.Tests.Shared;

namespace Booker.UnitTests;

/// <summary>
/// Runs the JavaScript module unit tests (tests/js, Node's built-in test runner) as part of the .NET suite, so the
/// diary's layout maths is checked wherever the C# tests run. Skipped, visibly, on a machine without Node.
/// </summary>
public sealed class JavaScriptModuleTests
{
    [Fact]
    public async Task Diary_layout_maths_passes_its_Node_tests()
    {
        var node = FindNode();
        if (node is null)
        {
            Assert.Skip("Node.js is not installed; run `node --test \"tests/js/*.test.mjs\"` where it is.");
        }

        var start = new ProcessStartInfo(node, ["--test", "tests/js/*.test.mjs"])
        {
            WorkingDirectory = RepositoryRoot.Find(),
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken);
        var errors = process.StandardError.ReadToEndAsync(TestContext.Current.CancellationToken);
        await process.WaitForExitAsync(TestContext.Current.CancellationToken);

        Assert.True(process.ExitCode == 0, await output + await errors);
        Assert.Contains("# fail 0", await output, StringComparison.Ordinal);
    }

    private static string? FindNode()
    {
        var names = OperatingSystem.IsWindows() ? new[] { "node.exe" } : ["node"];
        return (Environment.GetEnvironmentVariable("PATH") ?? string.Empty)
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .SelectMany(dir => names.Select(name => Path.Combine(dir, name)))
            .FirstOrDefault(File.Exists);
    }
}
