using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Cvte.IO;

namespace FloatingX;

internal sealed class FloatingSettings
{
    internal const int CurrentSchemaVersion = 2;

    internal static readonly IReadOnlyList<string> DefaultHiddenButtons = new[]
    {
        "EasiPlugin.FloatingX.Desktop.PreviousSlide",
        "EasiPlugin.FloatingX.Desktop.NextSlide"
    };

    private static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "EasiPlugin.FloatingX", "settings.json");

    private static DateTime _lastWriteTimeUtc;

    internal static FloatingSettings Current { get; private set; } = Load();

    public int SchemaVersion { get; set; }

    public List<string> ButtonOrder { get; set; } = new();

    public List<string> HiddenButtons { get; set; } = new(DefaultHiddenButtons);

    public bool PreferRecentCourseware { get; set; } = true;

    internal static void Save(IEnumerable<string> order, IEnumerable<string> hiddenButtons,
        bool preferRecentCourseware)
    {
        var settings = new FloatingSettings
        {
            SchemaVersion = CurrentSchemaVersion,
            ButtonOrder = Normalize(order),
            HiddenButtons = Normalize(hiddenButtons),
            PreferRecentCourseware = preferRecentCourseware
        };
        Write(settings);
        Current = settings;
        _lastWriteTimeUtc = File.GetLastWriteTimeUtc(FilePath);
    }

    internal static void ReloadIfChanged()
    {
        try
        {
            if (!File.Exists(FilePath))
            {
                if (_lastWriteTimeUtc != default)
                {
                    _lastWriteTimeUtc = default;
                    Current = CreateDefault();
                }

                return;
            }

            if (File.GetLastWriteTimeUtc(FilePath) != _lastWriteTimeUtc)
            {
                Current = Load();
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"无法检查悬浮窗设置更新，将继续使用当前设置：{ex}");
        }
    }

    private static FloatingSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                _lastWriteTimeUtc = File.GetLastWriteTimeUtc(FilePath);
                var settings = JsonSerializer.Deserialize<FloatingSettings>(File.ReadAllText(FilePath));
                if (settings != null)
                {
                    settings.ButtonOrder = Normalize(settings.ButtonOrder);
                    settings.HiddenButtons = Normalize(settings.HiddenButtons);
                    if (settings.SchemaVersion < CurrentSchemaVersion)
                    {
                        settings.HiddenButtons = Normalize(settings.HiddenButtons.Concat(DefaultHiddenButtons));
                        settings.SchemaVersion = CurrentSchemaVersion;
                        TryPersistMigration(settings);
                    }

                    return settings;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            Log.Warn($"无法读取悬浮窗设置，将使用默认值：{ex}");
        }

        return CreateDefault();
    }

    private static FloatingSettings CreateDefault() => new()
    {
        SchemaVersion = CurrentSchemaVersion,
        HiddenButtons = new List<string>(DefaultHiddenButtons),
        PreferRecentCourseware = true
    };

    private static void TryPersistMigration(FloatingSettings settings)
    {
        try
        {
            Write(settings);
            _lastWriteTimeUtc = File.GetLastWriteTimeUtc(FilePath);
        }
        catch (Exception ex)
        {
            Log.Warn($"无法写入迁移后的悬浮窗设置：{ex}");
        }
    }

    private static void Write(FloatingSettings settings)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        string temporaryPath = FilePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporaryPath, JsonSerializer.Serialize(settings,
                new JsonSerializerOptions { WriteIndented = true }));
            File.Move(temporaryPath, FilePath, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporaryPath))
            {
                File.Delete(temporaryPath);
            }
        }
    }

    private static List<string> Normalize(IEnumerable<string>? keys) =>
        (keys ?? Array.Empty<string>()).Where(key => !string.IsNullOrWhiteSpace(key))
        .Distinct(StringComparer.Ordinal).ToList();
}
