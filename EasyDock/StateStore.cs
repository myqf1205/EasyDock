using System.Text.Json;

namespace EasyDock;

public sealed class StateStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
    };

    public string DataDir { get; }
    public string StatePath => Path.Combine(DataDir, "state.json");
    public string BackupPath => StatePath + ".bak";
    public string LogPath => Path.Combine(DataDir, "easydock.log");
    public string IconCacheDir => Path.Combine(DataDir, "icon-cache");
    public string ShortcutsDir => Path.Combine(DataDir, "shortcuts");

    public StateStore(string dataDir)
    {
        DataDir = Path.GetFullPath(dataDir);
        Directory.CreateDirectory(DataDir);
        Directory.CreateDirectory(IconCacheDir);
    }

    public DockState Load()
    {
        foreach (string path in new[] { StatePath, BackupPath })
        {
            try
            {
                if (!File.Exists(path)) continue;
                string json = File.ReadAllText(path);
                var state = JsonSerializer.Deserialize<DockState>(json, JsonOptions) ?? new DockState();
                state.Settings ??= new DockSettings();
                state.Items ??= new List<string>();
                state.Settings.Clamp();
                state.Items = state.Items.Where(p => !string.IsNullOrWhiteSpace(p))
                    .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                return state;
            }
            catch
            {
                try
                {
                    if (File.Exists(path)) File.Copy(path, path + ".corrupt", overwrite: true);
                }
                catch { }
            }
        }
        return new DockState();
    }

    public void Save(DockState state)
    {
        state.Settings.Clamp();
        string json = JsonSerializer.Serialize(state, JsonOptions);
        string tmp = StatePath + ".tmp";
        File.WriteAllText(tmp, json);
        File.Move(tmp, StatePath, overwrite: true);
        try { File.Copy(StatePath, BackupPath, overwrite: true); } catch { }
    }
}
