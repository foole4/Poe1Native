namespace POE2Radar.Core;

public static class Poe1Paths
{
    public static string ProjectRoot { get; } = FindRoot();
    public static string ConfigDirectory => Path.Combine(ProjectRoot, "config");
    public static string SettingsFile => Path.Combine(ConfigDirectory, "poe1.json");
    public static string AtlasMapsFile => Path.Combine(ConfigDirectory, "atlas-maps.json");
    public static string IdentityOffsetsFile => Path.Combine(ConfigDirectory, "IdentityOffsets.json");
    public static string OffsetsDirectory => Path.Combine(ConfigDirectory, "offsets");
    public static string ExplorationDirectory => Path.Combine(ConfigDirectory, "Exploration");
    public static string OffsetFile(string build) => Path.Combine(OffsetsDirectory, build + ".json");

    public static void Prepare()
    {
        Directory.CreateDirectory(ConfigDirectory);
        Directory.CreateDirectory(OffsetsDirectory);
        Directory.CreateDirectory(ExplorationDirectory);
        string legacy = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PoE1Radar");
        if (!Directory.Exists(legacy)) return;
        CopyIfMissing(Path.Combine(legacy, "poe1.json"), SettingsFile);
        CopyIfMissing(Path.Combine(legacy, "atlas-maps.json"), AtlasMapsFile);
        CopyIfMissing(Path.Combine(legacy, "IdentityOffsets.json"), IdentityOffsetsFile);
        CopyFolder(Path.Combine(legacy, "offsets"), OffsetsDirectory);
        CopyFolder(Path.Combine(legacy, "Exploration"), ExplorationDirectory);
    }

    static string FindRoot()
    {
        foreach (var start in new[] { AppContext.BaseDirectory, Environment.CurrentDirectory })
        {
            var dir = new DirectoryInfo(start);
            while (dir != null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "run-platform.bat"))
                    || File.Exists(Path.Combine(dir.FullName, "run-poe1.bat")))
                    return dir.FullName;
                dir = dir.Parent;
            }
        }
        return Environment.CurrentDirectory;
    }

    static void CopyIfMissing(string source, string target)
    {
        try
        {
            if (File.Exists(target) || !File.Exists(source)) return;
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(source, target);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    static void CopyFolder(string source, string target)
    {
        try
        {
            if (!Directory.Exists(source)) return;
            Directory.CreateDirectory(target);
            foreach (var file in Directory.GetFiles(source))
                CopyIfMissing(file, Path.Combine(target, Path.GetFileName(file)));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
