using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Text.Json;
using PidanUI.Calculator;

namespace PidanUI.Calculator.Settings;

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
            AppSettings? loaded = JsonSerializer.Deserialize<AppSettings>(json, Options)
                ?? throw new JsonException("配置内容为空。");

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

    /// <summary>
    /// 把设置写入 config.json。先写临时文件再整体替换，避免写到一半断电 / 崩溃
    /// 留下半个 JSON（下次启动会被判为损坏并重置，用户设置全丢）。
    /// 写入失败（如只读目录）时忽略，不影响运行。
    /// </summary>
    public static void Save(AppSettings settings)
    {
        string tempPath = ConfigPath + ".tmp";
        try
        {
            string json = JsonSerializer.Serialize(settings, Options);
            File.WriteAllText(tempPath, json);

            if (File.Exists(ConfigPath))
            {
                // File.Replace 是原子替换；个别文件系统不支持时退回覆盖式 Move
                try
                {
                    File.Replace(tempPath, ConfigPath, destinationBackupFileName: null);
                }
                catch (IOException)
                {
                    File.Move(tempPath, ConfigPath, overwrite: true);
                }
                catch (PlatformNotSupportedException)
                {
                    File.Move(tempPath, ConfigPath, overwrite: true);
                }
            }
            else
            {
                File.Move(tempPath, ConfigPath);
            }
        }
        catch
        {
            // 写入失败不阻断应用；下次仍在内存中沿用当前设置。顺手清掉可能残留的临时文件。
            TryDelete(tempPath);
        }
    }

    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "临时文件清理失败不影响任何功能。")]
    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // 忽略
        }
    }
}
