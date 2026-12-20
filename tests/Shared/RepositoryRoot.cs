namespace Booker.Tests.Shared;

/// <summary>Finds the repository root (the folder that holds Booker.sln) from the test output folder.</summary>
internal static class RepositoryRoot
{
    public static string Find()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Booker.sln")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new InvalidOperationException("Could not find Booker.sln above the test output folder.");
    }
}
