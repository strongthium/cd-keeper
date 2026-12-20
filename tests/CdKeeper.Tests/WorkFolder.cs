namespace Strongthium.CdKeeper.Tests;

/// <summary>Folders for a test's files, beside the tests themselves rather than in the system's temp folder.</summary>
internal static class WorkFolder
{
    public static string Make(string name)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "work", $"{name}-{Guid.NewGuid():N}");
        Directory.CreateDirectory(path);
        return path;
    }
}
