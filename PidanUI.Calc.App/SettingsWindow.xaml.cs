using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using PidanUI.Calc.App.Services;
using PidanUI.Calc.App.Settings;
using PidanUI.Calc.Core;

namespace PidanUI.Calc.App;

/// <summary>
/// 设置窗口。左侧导航切换页面，右侧编辑设置项；保存时把值应用回引擎并持久化到 config.json。
/// 持有一份设置副本，取消时不写回，避免编辑中途污染运行中的引擎。
/// </summary>
public partial class SettingsWindow : Window
{
    private readonly CalculatorEngine _engine;
    private readonly AppSettings _settings;

    // 计算页选项与枚举/布尔值的映射
    private static readonly string[] AngleItems = ["度 (°)", "弧度 (rad)"];
    private static readonly string[] StartModeItems = ["输入值", "科学计算"];
    private static readonly string[] PrecisionItems = ["四舍五入（推荐）", "完整精度"];
    private static readonly CultureInfo invariant = CultureInfo.InvariantCulture;

    /// <summary>历史条数允许范围，与引擎 SetHistoryLimit 的钳制区间一致。</summary>
    private const int MinHistoryLimit = 1;
    private const int MaxHistoryLimit = 500;

    /// <summary>
    /// 构造时传入当前设置副本与引擎。设置副本由调用方 Load 后 Clone 传入，取消时不影响原对象。
    /// </summary>
    internal SettingsWindow(CalculatorEngine engine, AppSettings settings)
    {
        InitializeComponent();
        StylusInput.Enable(this);
        _engine = engine;
        _settings = settings;

        InitializeCombos();
        LoadSettingsToControls();
        UpdateDecimalPlacesEnabled();
        // 历史页不在这里读盘：ShowPage(3) 切到历史页时才加载，打开设置窗口保持轻量
        ShowPage(0);
    }

    // ==== 初始化

    private void InitializeCombos()
    {
        for (int i = 0; i <= 10; i++)
        {
            CboDecimalPlaces.Items.Add(i.ToString(invariant));
        }
        foreach (string item in AngleItems) CboAngleUnit.Items.Add(item);
        foreach (string item in StartModeItems) CboStartMode.Items.Add(item);
        foreach (string item in PrecisionItems) CboPrecision.Items.Add(item);
    }

    /// <summary>把设置值加载到各个控件。</summary>
    private void LoadSettingsToControls()
    {
        CboDecimalPlaces.SelectedIndex = Math.Clamp(_settings.DecimalPlaces, 0, 10);
        CboAngleUnit.SelectedIndex = _settings.AngleUnit == AngleUnit.Radian ? 1 : 0;
        CboStartMode.SelectedIndex = _settings.StartInInputMode ? 0 : 1;
        CboPrecision.SelectedIndex = _settings.Precision == PrecisionStrategy.FullPrecision ? 1 : 0;

        ChkThousands.IsChecked = _settings.UseThousandsSeparator;
        ChkScientific.IsChecked = _settings.UseScientificNotation;

        ChkTopmost.IsChecked = _settings.Topmost;
        ChkStartCentered.IsChecked = _settings.StartCentered;
        ChkRememberPosition.IsChecked = _settings.RememberPosition;

        ChkHistoryEnabled.IsChecked = _settings.HistoryEnabled;
        TxtHistoryLimit.Text = _settings.HistoryLimit.ToString(invariant);
    }

    // ==== 精度与小位数联动

    /// <summary>
    /// 完整精度策略忽略小数位数，此时禁止更改；仅"四舍五入"下小数位数可编辑。
    /// </summary>
    private void UpdateDecimalPlacesEnabled()
    {
        CboDecimalPlaces.IsEnabled = CboPrecision.SelectedIndex == 0;
    }

    private void CboPrecision_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        UpdateDecimalPlacesEnabled();
    }

    // ==== 导航切换

    private void ShowPage(int index)
    {
        PageCompute.Visibility = index == 0 ? Visibility.Visible : Visibility.Collapsed;
        PageDisplay.Visibility = index == 1 ? Visibility.Visible : Visibility.Collapsed;
        PageWindow.Visibility = index == 2 ? Visibility.Visible : Visibility.Collapsed;
        PageHistory.Visibility = index == 3 ? Visibility.Visible : Visibility.Collapsed;
        PageShortcuts.Visibility = index == 4 ? Visibility.Visible : Visibility.Collapsed;

        if (index == 3)
        {
            RefreshHistory();
        }
    }

    private void NavCompute_Click(object sender, RoutedEventArgs e) => ShowPage(0);
    private void NavDisplay_Click(object sender, RoutedEventArgs e) => ShowPage(1);
    private void NavWindow_Click(object sender, RoutedEventArgs e) => ShowPage(2);
    private void NavHistory_Click(object sender, RoutedEventArgs e) => ShowPage(3);
    private void NavShortcuts_Click(object sender, RoutedEventArgs e) => ShowPage(4);

    // ==== 历史记录

    /// <summary>
    /// 从 Histories 存档读取全部历史并按天分组显示：每天一个可折叠分组，展开后列出当天各条记录。
    /// 直接读文件而非内存，重启设置窗口后依然能看到往日历史。
    /// </summary>
    private void RefreshHistory()
    {
        // 类型名较长（IReadOnlyList<HistoryStoreService.DailyHistory>），保留 var
        var groups = HistoryStoreService.LoadAll();
        List<HistoryGroupItem> items = new(groups.Count);
        foreach (var group in groups)
        {
            List<string> lines = new(group.Entries.Count);
            foreach (var entry in group.Entries)
            {
                lines.Add($"{entry.Timestamp}  {entry.Expression}  =  {entry.Result}");
            }
            items.Add(new HistoryGroupItem { Date = group.Date, Lines = lines });
        }

        HistoryList.ItemsSource = items;
        HistoryEmptyHint.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>
    /// 清空全部历史：先二次确认（删除不可撤销），再在后台线程排空写队列并删除存档，
    /// 避免 Drain 的等待把 UI 线程卡住最坏 500ms。
    /// </summary>
    private async void ClearHistory_Click(object sender, RoutedEventArgs e)
    {
        MessageBoxResult answer = MessageBox.Show(
            this,
            "将删除全部历史存档（包括往日记录），此操作无法撤销。\n确定要清空吗？",
            AppConstants.AppName,
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning,
            MessageBoxResult.No);
        if (answer != MessageBoxResult.Yes)
        {
            return;
        }

        BtnClearHistory.IsEnabled = false;
        try
        {
            _engine.ClearHistory();
            // 排空队列与删文件都是 IO，交给线程池，界面保持可响应
            await Task.Run(HistoryStoreService.ClearAll);
            RefreshHistory();
            LogService.Info("历史记录已清空。");
        }
        catch (Exception ex)
        {
            // async void 没有调用方能接住异常，必须自己兜底，否则会直接终止进程
            LogService.Warn($"清空历史失败：{ex.Message}");
            MessageBox.Show(this, "清空历史失败，请稍后重试。", AppConstants.AppName, MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            BtnClearHistory.IsEnabled = true;
        }
    }

    /// <summary>历史条数输入框只接受数字（范围在保存时钳制）。</summary>
    private void TxtHistoryLimit_PreviewTextInput(object sender, System.Windows.Input.TextCompositionEventArgs e)
    {
        foreach (char c in e.Text)
        {
            if (c < '0' || c > '9')
            {
                e.Handled = true;
                return;
            }
        }
    }

    // ==== 保存 / 取消

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        // 历史条数：输入框里不是数字就保留原值，并把规范化后的数字写回输入框
        int historyLimit = _settings.HistoryLimit;
        if (int.TryParse(TxtHistoryLimit.Text.Trim(), NumberStyles.Integer, invariant, out int parsed))
        {
            historyLimit = Math.Clamp(parsed, MinHistoryLimit, MaxHistoryLimit);
        }
        TxtHistoryLimit.Text = historyLimit.ToString(invariant);

        // 关闭"记录历史"意味着内存与磁盘都不再保留：这次要一并删掉存档。
        // 删除不可撤销，先确认；用户不同意就把开关改回开启，其余设置照常保存。
        bool purgingHistory = _settings.HistoryEnabled && ChkHistoryEnabled.IsChecked != true;
        if (purgingHistory && HistoryStoreService.HasArchives())
        {
            MessageBoxResult answer = MessageBox.Show(
                this,
                "关闭“记录历史”会同时删除已保存的历史存档（包括往日记录），此操作无法撤销。\n确定要关闭吗？",
                AppConstants.AppName,
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning,
                MessageBoxResult.No);
            if (answer != MessageBoxResult.Yes)
            {
                ChkHistoryEnabled.IsChecked = true;
                purgingHistory = false;
            }
        }

        // 把控件值写回设置副本
        _settings.DecimalPlaces = CboDecimalPlaces.SelectedIndex;
        _settings.AngleUnit = CboAngleUnit.SelectedIndex == 1 ? AngleUnit.Radian : AngleUnit.Degree;
        _settings.StartInInputMode = CboStartMode.SelectedIndex == 0;
        _settings.Precision = CboPrecision.SelectedIndex == 1 ? PrecisionStrategy.FullPrecision : PrecisionStrategy.Rounded;

        _settings.UseThousandsSeparator = ChkThousands.IsChecked == true;
        _settings.UseScientificNotation = ChkScientific.IsChecked == true;

        _settings.Topmost = ChkTopmost.IsChecked == true;
        _settings.StartCentered = ChkStartCentered.IsChecked == true;
        _settings.RememberPosition = ChkRememberPosition.IsChecked == true;

        _settings.HistoryEnabled = ChkHistoryEnabled.IsChecked == true;
        _settings.HistoryLimit = historyLimit;

        // 应用回引擎并持久化
        _engine.SetDecimalPlaces(_settings.DecimalPlaces);
        _engine.SetAngleUnit(_settings.AngleUnit);
        _engine.SetDisplayOptions(_settings.UseThousandsSeparator, _settings.UseScientificNotation, _settings.Precision);
        _engine.SetHistoryLimit(_settings.HistoryLimit);
        _engine.SetHistoryEnabled(_settings.HistoryEnabled);
        SettingsService.Save(_settings);

        if (purgingHistory)
        {
            // 排空写队列与删文件都是 IO：丢给线程池，别让保存按钮卡住半秒
            if (sender is System.Windows.Controls.Button saveButton)
            {
                saveButton.IsEnabled = false;
            }
            try
            {
                await Task.Run(HistoryStoreService.ClearAll);
                RefreshHistory();
                LogService.Info("已关闭记录历史，并清空历史存档。");
            }
            catch (Exception ex)
            {
                // async void 没有调用方接异常，必须自己兜底
                LogService.Warn($"关闭记录历史时删除存档失败：{ex.Message}");
            }
            finally
            {
                if (sender is System.Windows.Controls.Button restoreButton)
                {
                    restoreButton.IsEnabled = true;
                }
            }
        }

        DialogResult = true;
        Close();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}

/// <summary>历史记录的一个日期分组：可折叠标题为日期，展开内容为当天记录行。</summary>
internal sealed class HistoryGroupItem
{
    public string Date { get; init; } = string.Empty;
    public IReadOnlyList<string> Lines { get; init; } = [];
}
