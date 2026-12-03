using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Unicode;
using IpConfig.Models;

namespace IpConfig.Services;

/// <summary>
/// Cartella dei dati: accanto all'eseguibile (app portatile). Se non è scrivibile
/// si usa %AppData%\IpConfig.
/// </summary>
public static class DataPaths
{
    public static string Folder { get; } = Resolve();

    private static string Resolve()
    {
        var exeDir = AppContext.BaseDirectory;
        try
        {
            var test = Path.Combine(exeDir, ".write-test");
            File.WriteAllText(test, "");
            File.Delete(test);
            return exeDir;
        }
        catch
        {
            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "IpConfig");
            Directory.CreateDirectory(dir);
            return dir;
        }
    }
}

internal static class JsonFile
{
    public static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.Create(UnicodeRanges.All),
    };

    public static void WriteAtomic<T>(string path, T value)
    {
        var temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(value, Options));
        File.Move(temp, path, overwrite: true);
    }
}

public sealed class ProfileFile
{
    public int Version { get; set; } = 1;
    public List<Profile> Profiles { get; set; } = [];
}

public static class ProfileStore
{
    public static string FilePath => Path.Combine(DataPaths.Folder, "profiles.json");

    public static List<Profile> Load() => File.Exists(FilePath) ? LoadFrom(FilePath) : [];

    public static List<Profile> LoadFrom(string path)
    {
        var file = JsonSerializer.Deserialize<ProfileFile>(File.ReadAllText(path), JsonFile.Options);
        return file?.Profiles ?? [];
    }

    public static void Save(IEnumerable<Profile> profiles) => SaveTo(FilePath, profiles);

    public static void SaveTo(string path, IEnumerable<Profile> profiles) =>
        JsonFile.WriteAtomic(path, new ProfileFile { Profiles = profiles.ToList() });
}

public static class SettingsStore
{
    public static string FilePath => Path.Combine(DataPaths.Folder, "settings.json");

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath), JsonFile.Options) ?? new AppSettings();
        }
        catch
        {
            // File rovinato: si riparte dalle impostazioni predefinite.
        }
        return new AppSettings();
    }

    public static void Save(AppSettings settings)
    {
        try { JsonFile.WriteAtomic(FilePath, settings); }
        catch { }
    }
}
