using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;
using PidanUI.Calculator.Mvvm;
using PidanUI.Calculator.Services;
using PidanUI.Calculator.Settings;
using PidanUI.Calculator.Engine;

namespace PidanUI.Calculator.ViewModels;

/// <summary>
/// 设置窗口视图模型：把一份设置副本映射成可绑定的属性，保存时应用回引擎并落盘。
/// 历史页的数据在切到该页时才异步读取（<see cref="LoadHistoryAsync"/>），界面不会因为读盘而卡住。
/// </summary>
internal sealed class SettingsViewModel : ObservableObject
{
    /// <summary>历史条数允许范围，与引擎 SetHistoryLimit 的钳制区间一致。</summary>
    private const int MinHistoryLimit = 1;
    private const int MaxHistoryLimit = 500;

    /// <summary>历史页在左侧导航里的序号。</summary>
    private const int HistoryPageIndex = 3;

    private static readonly CultureInfo invariant = CultureInfo.InvariantCulture;

    private readonly CalculatorEngine _engine;
    private readonly AppSettings _settings;
    private readonly IAppDialogService _dialogs;

    private int _selectedPage;
    private int _decimalPlacesIndex;
    private int _angleUnitIndex;
    private int _startModeIndex;
    private int _precisionIndex;
    private bool _useThousandsSeparator;
    private bool _useScientificNotation;
    private bool _topmost;
    private bool _startCentered;
    private bool _rememberPosition;
    private bool _historyEnabled;
    private string _historyLimitText = "50";
    private bool _isLoadingHistory;
    private string _statusText = string.Empty;

    internal SettingsViewModel(CalculatorEngine engine, AppSettings settings, IAppDialogService dialogs)
    {
        _engine = engine;
        _settings = settings;
        _dialogs = dialogs;

        NavigateCommand = new RelayCommand<string>(Navigate);
        SaveCommand = new AsyncRelayCommand(SaveAsync);
        CancelCommand = new RelayCommand(() => CloseRequested?.Invoke(this, false));
        ClearHistoryCommand = new AsyncRelayCommand(ClearHistoryAsync);
        OpenRepositoryCommand = new RelayCommand(OpenRepository);
    }

    /// <summary>请求关闭窗口：参数 true 表示保存（DialogResult = true）。</summary>
    public event EventHandler<bool>? CloseRequested;

    // ==== 下拉框选项

    public IReadOnlyList<string> DecimalPlaceOptions { get; } =
        [.. Enumerable.Range(0, 11).Select(i => i.ToString(invariant))];

    public IReadOnlyList<string> AngleOptions { get; } = ["度 (°)", "弧度 (rad)"];

    public IReadOnlyList<string> StartModeOptions { get; } = ["输入值", "科学计算"];

    public IReadOnlyList<string> PrecisionOptions { get; } = ["四舍五入（推荐）", "完整精度"];

    // ==== 计算页

    public int DecimalPlacesIndex
    {
        get => _decimalPlacesIndex;
        set => SetProperty(ref _decimalPlacesIndex, value);
    }

    public int AngleUnitIndex
    {
        get => _angleUnitIndex;
        set => SetProperty(ref _angleUnitIndex, value);
    }

    public int StartModeIndex
    {
        get => _startModeIndex;
        set => SetProperty(ref _startModeIndex, value);
    }

    /// <summary>完整精度策略忽略小数位数，此时禁止更改。</summary>
    public int PrecisionIndex
    {
        get => _precisionIndex;
        set
        {
            if (SetProperty(ref _precisionIndex, value))
            {
                OnPropertyChanged(nameof(IsDecimalPlacesEnabled));
            }
        }
    }

    public bool IsDecimalPlacesEnabled => _precisionIndex == 0;

    // ==== 显示页

    public bool UseThousandsSeparator
    {
        get => _useThousandsSeparator;
        set => SetProperty(ref _useThousandsSeparator, value);
    }

    public bool UseScientificNotation
    {
        get => _useScientificNotation;
        set => SetProperty(ref _useScientificNotation, value);
    }

    // ==== 窗口页

    public bool Topmost
    {
        get => _topmost;
        set => SetProperty(ref _topmost, value);
    }

    public bool StartCentered
    {
        get => _startCentered;
        set => SetProperty(ref _startCentered, value);
    }

    public bool RememberPosition
    {
        get => _rememberPosition;
        set => SetProperty(ref _rememberPosition, value);
    }

    // ==== 历史页

    public bool HistoryEnabled
    {
        get => _historyEnabled;
        set => SetProperty(ref _historyEnabled, value);
    }

    /// <summary>历史最多保存条数（文本框原文；保存时钳制到 1..500，非数字回落到原值）。</summary>
    public string HistoryLimitText
    {
        get => _historyLimitText;
        set => SetProperty(ref _historyLimitText, value);
    }

    /// <summary>按天分组的历史，绑定给历史页的列表。</summary>
    public ObservableCollection<HistoryGroupViewModel> HistoryGroups { get; } = [];

    public bool IsLoadingHistory
    {
        get => _isLoadingHistory;
        private set
        {
            if (SetProperty(ref _isLoadingHistory, value))
            {
                OnPropertyChanged(nameof(HistoryEmptyVisibility));
                OnPropertyChanged(nameof(HistoryLoadingVisibility));
            }
        }
    }

    public Visibility HistoryEmptyVisibility =>
        !_isLoadingHistory && HistoryGroups.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

    public Visibility HistoryLoadingVisibility =>
        _isLoadingHistory ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>底部状态栏文案。</summary>
    public string StatusText
    {
        get => _statusText;
        private set => SetProperty(ref _statusText, value);
    }

    // ==== 页面切换

    /// <summary>当前页序号：0 计算 / 1 显示 / 2 窗口 / 3 历史记录 / 4 快捷键 / 5 关于。</summary>
    public int SelectedPage
    {
        get => _selectedPage;
        set
        {
            if (!SetProperty(ref _selectedPage, value))
            {
                return;
            }

            OnPropertyChanged(nameof(ComputePageVisibility));
            OnPropertyChanged(nameof(DisplayPageVisibility));
            OnPropertyChanged(nameof(WindowPageVisibility));
            OnPropertyChanged(nameof(HistoryPageVisibility));
            OnPropertyChanged(nameof(ShortcutsPageVisibility));
            OnPropertyChanged(nameof(AboutPageVisibility));

            if (value == HistoryPageIndex)
            {
                // 读盘放到后台：切页不阻塞界面
                _ = LoadHistoryAsync();
            }
        }
    }

    public Visibility ComputePageVisibility => PageVisibility(0);

    public Visibility DisplayPageVisibility => PageVisibility(1);

    public Visibility WindowPageVisibility => PageVisibility(2);

    public Visibility HistoryPageVisibility => PageVisibility(3);

    public Visibility ShortcutsPageVisibility => PageVisibility(4);

    public Visibility AboutPageVisibility => PageVisibility(5);

    // ==== 关于页 // 只读信息，说明这个计算器从哪来；文案本身在 AboutSection

    /// <summary>页面标题。</summary>
    public string AboutHeading => AboutSection.Heading;

    /// <summary>应用名 + 对外发布版本（AppConstants.ReleaseVersion），显示在关于页顶部。</summary>
    public string AboutTitle => AboutSection.Title;

    /// <summary>关于页第二行：程序集版本，和发布版本分开标，方便对着反馈定位构建。</summary>
    public string AboutVersionDetail => AboutSection.VersionDetail;

    /// <summary>简介段：说明本项目由 EggyUI 计算器重构而来。</summary>
    public string AboutIntro => AboutSection.Intro;

    /// <summary>「重构覆盖」小节标题。</summary>
    public string AboutCoverageHeading => AboutSection.CoverageHeading;

    /// <summary>「重构覆盖」条目。</summary>
    public IReadOnlyList<string> AboutCoverage => AboutSection.Coverage;

    /// <summary>「工程信息」小节标题。</summary>
    public string AboutFactsHeading => AboutSection.FactsHeading;

    /// <summary>关于页的技术与工程信息，一行一条。</summary>
    public IReadOnlyList<string> AboutFacts => AboutSection.Facts;

    /// <summary>源码入口按钮文本。</summary>
    public string AboutRepositoryButtonText => AboutSection.RepositoryButtonText;

    /// <summary>页脚：原作者与分发许可。</summary>
    public string AboutFooter => AboutSection.Footer;

    // ==== 命令

    public RelayCommand<string> NavigateCommand { get; }

    public AsyncRelayCommand SaveCommand { get; }

    public RelayCommand CancelCommand { get; }

    public AsyncRelayCommand ClearHistoryCommand { get; }

    public RelayCommand OpenRepositoryCommand { get; }

    // ==== 初始化

    /// <summary>把设置副本加载到各属性；默认停在计算页，历史页按需再读盘。</summary>
    public void Initialize()
    {
        DecimalPlacesIndex = Math.Clamp(_settings.DecimalPlaces, 0, 10);
        AngleUnitIndex = _settings.AngleUnit == AngleUnit.Radian ? 1 : 0;
        StartModeIndex = _settings.StartInInputMode ? 0 : 1;
        PrecisionIndex = _settings.Precision == PrecisionStrategy.FullPrecision ? 1 : 0;

        UseThousandsSeparator = _settings.UseThousandsSeparator;
        UseScientificNotation = _settings.UseScientificNotation;

        Topmost = _settings.Topmost;
        StartCentered = _settings.StartCentered;
        RememberPosition = _settings.RememberPosition;

        HistoryEnabled = _settings.HistoryEnabled;
        HistoryLimitText = _settings.HistoryLimit.ToString(invariant);

        SelectedPage = 0;
    }

    // ==== 历史读取

    /// <summary>在后台读取全部历史存档并按天分组；切换页面与清空之后调用。</summary>
    public async Task LoadHistoryAsync()
    {
        IsLoadingHistory = true;
        try
        {
            IReadOnlyList<HistoryStoreService.DailyHistory> groups = await HistoryStoreService.LoadAllAsync();
            HistoryGroups.Clear();
            foreach (HistoryStoreService.DailyHistory group in groups)
            {
                HistoryGroups.Add(new HistoryGroupViewModel(
                    group.Date,
                    [.. group.Entries.Select(e => $"{e.Timestamp}  {e.Expression}  =  {e.Result}")]));
            }

            OnPropertyChanged(nameof(HistoryEmptyVisibility));
        }
        finally
        {
            IsLoadingHistory = false;
        }
    }

    // ==== 保存 / 取消 / 清空

    private async Task SaveAsync()
    {
        // 历史条数：输入框里不是数字就保留原值，并把规范化后的数字写回输入框
        int historyLimit = _settings.HistoryLimit;
        if (int.TryParse(_historyLimitText.Trim(), NumberStyles.Integer, invariant, out int parsed))
        {
            historyLimit = Math.Clamp(parsed, MinHistoryLimit, MaxHistoryLimit);
        }
        HistoryLimitText = historyLimit.ToString(invariant);

        // 关闭"记录历史"意味着内存与磁盘都不再保留：这次要一并删掉存档。
        // 删除不可撤销，先确认；用户不同意就把开关改回开启，其余设置照常保存。
        bool purgingHistory = _settings.HistoryEnabled && !HistoryEnabled;
        if (purgingHistory && HistoryStoreService.HasArchives()
            && !_dialogs.Confirm("关闭“记录历史”会同时删除已保存的历史存档（包括往日记录），此操作无法撤销。\n确定要关闭吗？"))
        {
            HistoryEnabled = true;
            purgingHistory = false;
        }

        // 把属性值写回设置副本
        _settings.DecimalPlaces = DecimalPlacesIndex;
        _settings.AngleUnit = AngleUnitIndex == 1 ? AngleUnit.Radian : AngleUnit.Degree;
        _settings.StartInInputMode = StartModeIndex == 0;
        _settings.Precision = PrecisionIndex == 1 ? PrecisionStrategy.FullPrecision : PrecisionStrategy.Rounded;

        _settings.UseThousandsSeparator = UseThousandsSeparator;
        _settings.UseScientificNotation = UseScientificNotation;

        _settings.Topmost = Topmost;
        _settings.StartCentered = StartCentered;
        _settings.RememberPosition = RememberPosition;

        _settings.HistoryEnabled = HistoryEnabled;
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
            // 排空写队列与删文件都是 IO：交给线程池，保存按钮在命令执行期间自动禁用
            try
            {
                await Task.Run(HistoryStoreService.ClearAll);
                await LoadHistoryAsync();
                LogService.Info("已关闭记录历史，并清空历史存档。");
            }
            catch (Exception ex)
            {
                LogService.Warn($"关闭记录历史时删除存档失败：{ex.Message}");
            }
        }

        CloseRequested?.Invoke(this, true);
    }

    private async Task ClearHistoryAsync()
    {
        if (!_dialogs.Confirm("将删除全部历史存档（包括往日记录），此操作无法撤销。\n确定要清空吗？"))
        {
            return;
        }

        try
        {
            _engine.ClearHistory();
            await Task.Run(HistoryStoreService.ClearAll);
            await LoadHistoryAsync();
            StatusText = "历史已清空";
            LogService.Info("历史记录已清空。");
        }
        catch (Exception ex)
        {
            LogService.Warn($"清空历史失败：{ex.Message}");
            _dialogs.ShowWarning("清空历史失败，请稍后重试。");
        }
    }

    // ==== 内部

    private void Navigate(string? page)
    {
        SelectedPage = page switch
        {
            "Display" => 1,
            "Window" => 2,
            "History" => 3,
            "Shortcuts" => 4,
            "About" => 5,
            _ => 0
        };
    }

    /// <summary>关于页：用系统浏览器打开发布仓库（地址在 AppConstants 里）。</summary>
    private void OpenRepository() => _dialogs.OpenUrl(AppConstants.RepositoryUrl);

    private Visibility PageVisibility(int index) =>
        _selectedPage == index ? Visibility.Visible : Visibility.Collapsed;
}
