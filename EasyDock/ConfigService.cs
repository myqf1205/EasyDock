using System.Text;
using System.Text.Json;

namespace EasyDock;

public sealed class DockConfigFile
{
    public string Format { get; set; } = ConfigService.FormatName;
    public int Version { get; set; } = ConfigService.CurrentVersion;
    public DateTime ExportedAtUtc { get; set; } = DateTime.UtcNow;
    public DockSettings Settings { get; set; } = new();
    public List<string> Items { get; set; } = new();
}

/// <summary>
/// Portable full configuration (settings + ordered Dock icon paths).
/// It is deliberately kept in Roaming AppData, NOT beside the executable.
/// </summary>
public sealed class ConfigService
{
    public const string FormatName = "EasyDock.Config";
    public const int CurrentVersion = 2; // v2: BlurMode + BackgroundBlurPercent (v1 stores legacy BackgroundBlur DIP)
    private const int MaximumItems = 32;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
    };

    public string ConfigDir { get; }
    public string ConfigPath { get; }
    public bool Exists => File.Exists(ConfigPath);

    public ConfigService(string? configDir = null)
    {
        ConfigDir = Path.GetFullPath(configDir ??
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "EasyDock"));
        ConfigPath = Path.Combine(ConfigDir, "config.json");
    }

    public void EnsureDirectory() => Directory.CreateDirectory(ConfigDir);

    public string Export(DockState state)
    {
        EnsureDirectory();
        var file = new DockConfigFile
        {
            Format = FormatName,
            Version = CurrentVersion,
            ExportedAtUtc = DateTime.UtcNow,
            Settings = state.Settings.Clone(),
            Items = state.Items.ToList(),
        };
        file.Settings.Clamp();
        string json = JsonSerializer.Serialize(file, JsonOptions);
        string tmp = ConfigPath + ".tmp";
        File.WriteAllText(tmp, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        File.Move(tmp, ConfigPath, overwrite: true);
        return ConfigPath;
    }

    public DockState Import()
    {
        if (!File.Exists(ConfigPath))
            throw new FileNotFoundException("还没有配置文件，请先导出或把 config.json 放到 AppData\\EasyDock。", ConfigPath);
        return Parse(File.ReadAllText(ConfigPath, Encoding.UTF8));
    }

    public static DockState Parse(string json)
    {
        DockConfigFile? file;
        try
        {
            file = JsonSerializer.Deserialize<DockConfigFile>(json, JsonOptions);
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("配置文件不是有效的 JSON 格式。", ex);
        }
        if (file == null)
            throw new InvalidDataException("配置文件内容为空或无法解析。");
        if (!string.IsNullOrWhiteSpace(file.Format) &&
            !string.Equals(file.Format, FormatName, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"未知的配置文件格式：{file.Format}");
        if (file.Version < 1 || file.Version > CurrentVersion)
            throw new InvalidDataException($"不支持的配置文件版本：{file.Version}");
        if (file.Settings == null)
            throw new InvalidDataException("配置文件缺少 Settings 设置。");

        var state = new DockState
        {
            Settings = file.Settings,
            Items = new List<string>(),
        };
        state.Settings.Clamp();
        foreach (string raw in file.Items ?? new List<string>())
        {
            if (string.IsNullOrWhiteSpace(raw)) continue;
            string trimmed = raw.Trim();
            string normalized;
            try { normalized = Path.IsPathFullyQualified(trimmed) ? Path.GetFullPath(trimmed) : trimmed; }
            catch { normalized = trimmed; }
            if (state.Items.Any(p => string.Equals(p, normalized, StringComparison.OrdinalIgnoreCase))) continue;
            state.Items.Add(normalized);
            if (state.Items.Count >= MaximumItems) break;
        }
        return state;
    }

    public void Delete()
    {
        try { if (File.Exists(ConfigPath)) File.Delete(ConfigPath); } catch { }
        try { if (File.Exists(ConfigPath + ".tmp")) File.Delete(ConfigPath + ".tmp"); } catch { }
    }
}
