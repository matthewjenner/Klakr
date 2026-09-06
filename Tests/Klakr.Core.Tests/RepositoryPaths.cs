namespace Klakr.Core.Tests;

/// <summary>
/// Locates repository files from the test output directory, so tests can assert against the real
/// checked-in sources rather than against copies that could drift out of step with them.
/// </summary>
internal static class RepositoryPaths
{
    private static readonly string[] SolutionFileNames = ["Klakr.slnx", "Klakr.sln"];

    /// <summary>The repository root.</summary>
    /// <exception cref="InvalidOperationException">No ancestor directory contains a solution file.</exception>
    public static string Root { get; } = FindRoot();

    /// <summary>Resolves a repository-relative path.</summary>
    /// <param name="relativePath">Path relative to the repository root.</param>
    /// <returns>The absolute path.</returns>
    public static string Resolve(string relativePath) => Path.Combine(Root, relativePath);

    private static string FindRoot()
    {
        DirectoryInfo? current = new(AppContext.BaseDirectory);

        while (current is not null)
        {
            foreach (string solutionFileName in SolutionFileNames)
            {
                if (File.Exists(Path.Combine(current.FullName, solutionFileName)))
                {
                    return current.FullName;
                }
            }

            current = current.Parent;
        }

        throw new InvalidOperationException(
            $"Could not locate the repository root above '{AppContext.BaseDirectory}'.");
    }
}
