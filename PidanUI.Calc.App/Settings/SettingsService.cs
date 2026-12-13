using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Text.Json;
using PidanUI.Calc.App;

namespace PidanUI.Calc.App.Settings;

/// <summary>
/// config.json 持久化。文件放在可执行文件同目录，便于绿色部署与用户直接查看。
/// 读取失败（文件损坏 / 字段类型不匹配 / 越界）时静默重置为默认并回写，
/// 保证设置永远不会因一次坏数据导致应用无法启动。
/// </summary>
internal static class SettingsService
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        PropertyNameCaseInsensitive = true,
    };

    /// <summary>配置文件绝对路径（exe 同目录下的 config.json）。</summary>
    public static string ConfigPath { get; } =
        Path.Combine(System.AppContext.BaseDirectory, AppConstants.ConfigFileName);

    /// <summary>
    /// 读取设置。任何异常都视为损坏：回退默认并立即重写文件。
    /// 返回 out 参数 damaged 供界面提示"已自动修复"。
    /// </summary>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Any malformed config must fall back to defaults so the app always starts.")]
    public static AppSettings Load(out bool damaged)
    {
        damaged = false;
        try
        {
            if (!File.Exists(ConfigPath))
            {
                AppSettings fresh = new();
                Save(fresh);
                return fresh;
            }

            string json = File.ReadAllText(ConfigPath);
            AppSettings? loaded = JsonSerializer.Deserialize<AppSettings>(json, Options);
            if (loaded is null)
            {
                throw new JsonException("配置内容为空。");
            }

            // 范围钳制：防止手工编辑把值写到引擎无法接受的范围。
            loaded.DecimalPlaces = Math.Clamp(loaded.DecimalPlaces, 0, 10);
            loaded.HistoryLimit = Math.Clamp(loaded.HistoryLimit, 1, 500);
            return loaded;
        }
        catch
        {
            // 损坏：重置并回写，让下一次启动直接读到健康文件。
            damaged = true;
            AppSettings reset = new();
            Save(reset);
            return reset;
        }
    }

    /// <summary>把设置写入 config.json。写入失败（如只读目录）时忽略，不影响运行。</summary>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Write failures must not block the running app.")]
    public static void Save(AppSettings settings)
    {
        try
        {
            string json = JsonSerializer.Serialize(settings, Options);
            File.WriteAllText(ConfigPath, json);
        }
        catch
        {
            // 写入失败不阻断应用；下次仍在内存中沿用当前设置。
        }
    }
}
