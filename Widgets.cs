using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;

public sealed class CardSettings
{
    public string Source { get; set; }
    public double? Left { get; set; }
    public double? Top { get; set; }
    public bool Topmost { get; set; }
    public int Minutes { get; set; }
    public int OpacityPercent { get; set; }
    public Quote Quote { get; set; }
    public string Photo { get; set; }
    public double Zoom { get; set; }
    public double CropX { get; set; }
    public double CropY { get; set; }
    public int Period { get; set; }
    public bool ShowDelta { get; set; }
    public bool ShowChart { get; set; }
    public List<DailyPoint> BankHistory { get; set; }

    public CardSettings()
    {
        Source = "hana";
        Minutes = 5;
        Period = 1;
        OpacityPercent = 100;
        Topmost = true;
        Zoom = 1;
        CropX = CropY = 0.5;
    }
}

public sealed class UserSettings
{
    public List<CardSettings> Cards { get; set; }
    public string ProtectedKey { get; set; }
    public bool NaverDefaultApplied { get; set; }
    public Dictionary<string, List<MinutePoint>> Observed { get; set; }

    public UserSettings() { Cards = new List<CardSettings>(); }
}

internal sealed class WidgetApp
{
    private const string MutexName = @"Local\GodaGlobal.HanaUsdKrwWidget.Executable";
    private const string ShowEventName = @"Local\GodaGlobal.HanaUsdKrwWidget.Show";
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string StartupName = "GodaGlobalHanaFxWidget";

    private readonly JavaScriptSerializer json = new JavaScriptSerializer();
    private readonly Application app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
    private readonly string configDir;
    private readonly string configPath;
    private readonly UserSettings settings;
    private readonly List<Card> cards = new List<Card>();
    private readonly string exePath = "\"" + Assembly.GetExecutingAssembly().Location + "\"";
    private readonly Func<RateSource, string, Quote, Quote> testFetch;
    private bool quitting;

    internal WidgetApp(string folder, Func<RateSource, string, Quote, Quote> fixture = null)
    {
        configDir = folder;
        configPath = Path.Combine(folder, "widgets.json");
        testFetch = fixture;
        settings = ReadSettings();
        if (settings.Observed == null) settings.Observed = new Dictionary<string, List<MinutePoint>>();
        if (settings.Cards == null)
            settings.Cards = new List<CardSettings>();
        settings.Cards.RemoveAll(card => card == null);
        MigrateRemovedSources();
        if (!settings.NaverDefaultApplied)
        {
            settings.NaverDefaultApplied = true;
            if (!settings.Cards.Exists(card => card.Source == RateSource.NaverHanaId))
                settings.Cards.Add(NewCard(RateSource.Find(RateSource.NaverHanaId)));
        }
        if (settings.Cards.Count == 0)
            settings.Cards.Add(NewCard(RateSource.Find(RateSource.NaverHanaId)));
    }

    /// <summary>
    /// 없어진 출처(예전 Yahoo 시장 시세, NH농협·KDB산업·Sh수협은행)를 쓰던 위젯을 네이버 · 하나은행으로 옮깁니다.
    /// 네이버 · 하나은행 위젯이 이미 있으면 중복 창을 만들지 않고 제거합니다.
    /// </summary>
    private void MigrateRemovedSources()
    {
        var hasNaver = settings.Cards.Exists(card => card.Source == RateSource.NaverHanaId);
        foreach (var card in settings.Cards.ToArray())
        {
            if (card.Source == null || RateSource.Exists(card.Source))
                continue;
            if (!hasNaver)
            {
                card.Source = RateSource.NaverHanaId;
                card.Quote = null;
                card.BankHistory = null;
                card.Minutes = 1;
                hasNaver = true;
            }
            else
            {
                settings.Cards.Remove(card);
                RemovePhoto(card.Photo);
            }
        }
        settings.Observed.Remove(RateSource.RemovedMarketId);
    }

    private UserSettings ReadSettings()
    {
        try
        {
            if (File.Exists(configPath))
                return json.Deserialize<UserSettings>(File.ReadAllText(configPath)) ?? new UserSettings();
            var legacy = Path.Combine(configDir, "settings.json");
            if (File.Exists(legacy))
                return new UserSettings { Cards = new List<CardSettings>
                    { json.Deserialize<CardSettings>(File.ReadAllText(legacy)) ?? new CardSettings() } };
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        catch (ArgumentException) { }
        catch (InvalidOperationException) { }
        return new UserSettings();
    }

    internal void Save()
    {
        try
        {
            Directory.CreateDirectory(configDir);
            var pending = configPath + ".tmp";
            File.WriteAllText(pending, json.Serialize(settings), new UTF8Encoding(false));
            if (File.Exists(configPath))
                File.Replace(pending, configPath, null);
            else
                File.Move(pending, configPath);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    internal string PhotoPath(string name)
    {
        Guid imageId;
        return Guid.TryParseExact(Path.GetFileNameWithoutExtension(name), "N", out imageId)
            ? Path.Combine(configDir, "photos", imageId.ToString("N") + ".png") : null;
    }

    internal void RemovePhoto(string name)
    {
        var path = PhotoPath(name);
        if (path == null)
            return;
        try { File.Delete(path); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    internal bool HasKey { get { return !string.IsNullOrEmpty(ApiKey()); } }

    private string ApiKey()
    {
        if (string.IsNullOrEmpty(settings.ProtectedKey))
            return null;
        try
        {
            var bytes = ProtectedData.Unprotect(Convert.FromBase64String(settings.ProtectedKey), null, DataProtectionScope.CurrentUser);
            return Encoding.UTF8.GetString(bytes);
        }
        catch (CryptographicException) { return null; }
        catch (FormatException) { return null; }
    }

    internal void SetApiKey(Window owner)
    {
        var field = new PasswordBox { Margin = new Thickness(0, 8, 0, 8) };
        if (!Editors.Prompt(owner, "서울외국환 인증키", "한국수출입은행 환율 API에서 발급받은 키를 입력하세요.", field,
            () => string.IsNullOrWhiteSpace(field.Password) ? "인증키를 입력해 주세요." : null, RateSource.KeyPage))
            return;
        var raw = Encoding.UTF8.GetBytes(field.Password.Trim());
        settings.ProtectedKey = Convert.ToBase64String(ProtectedData.Protect(raw, null, DataProtectionScope.CurrentUser));
        Save();
        foreach (var card in cards)
            card.RefreshAfterKeyChange();
    }

    internal Task<Quote> Fetch(RateSource source, Quote cached)
    {
        var key = source.Id == RateSource.SeoulId ? ApiKey() : null;
        return Task.Run(() => testFetch == null ? source.Fetch(key, cached) : testFetch(source, key, cached));
    }

    private static CardSettings NewCard(RateSource source)
    {
        var entry = new CardSettings { Source = source.Id };
        if (source.IsNaver)
        {
            entry.Minutes = 1;
            entry.ShowDelta = true;
        }
        return entry;
    }

    internal void Add(RateSource source)
    {
        var entry = NewCard(source);
        settings.Cards.Add(entry);
        Show(entry);
        Save();
    }

    private void Show(CardSettings entry)
    {
        var card = new Card(this, entry, cards.Count);
        cards.Add(card);
        card.Window.Show();
    }

    internal void Remove(Card card)
    {
        if (cards.Count <= 1)
            return;
        cards.Remove(card);
        settings.Cards.Remove(card.Settings);
        RemovePhoto(card.Settings.Photo);
        card.Window.Close();
        Save();
    }

    /// <summary>모든 위젯을 화면 오른쪽 위부터 다시 배치합니다. 모니터 구성이 바뀌어 창이 안 보일 때 씁니다.</summary>
    internal void Arrange()
    {
        for (var i = 0; i < cards.Count; i++)
            cards[i].ResetPosition(i);
        Save();
    }

    /// <summary>실행 파일을 한 번 더 열면 숨은 위젯을 앞으로 가져옵니다.</summary>
    private void BringToFront()
    {
        foreach (var card in cards)
            card.BringToFront();
    }

    internal static bool CopyText(Window owner, string text)
    {
        // 다른 프로그램이 클립보드를 잡고 있으면 실패할 수 있어 몇 번 다시 시도합니다.
        for (var attempt = 0; attempt < 5; attempt++)
        {
            try { Clipboard.SetText(text); return true; }
            catch (System.Runtime.InteropServices.COMException) { Thread.Sleep(60); }
            catch (System.Runtime.InteropServices.ExternalException) { Thread.Sleep(60); }
        }
        MessageBox.Show(owner, "클립보드를 사용할 수 없습니다. 잠시 후 다시 시도해 주세요.", "복사 실패");
        return false;
    }

    internal static void OpenLink(Window owner, string url)
    {
        try { Process.Start(url); }
        catch (Exception error) { MessageBox.Show(owner, url + "\n\n" + error.Message, "링크를 열 수 없습니다"); }
    }

    internal List<MinutePoint> Observations(string source)
    {
        List<MinutePoint> points;
        return settings.Observed.TryGetValue(source, out points) ? points : null;
    }

    internal void RecordObservation(string source, decimal rate, long now)
    {
        if (source != RateSource.SeoulId && rate > 0)
            settings.Observed[source] = RateChange.RecordMinute(Observations(source), rate, now);
    }

    internal bool CanRemove { get { return cards.Count > 1; } }

    internal static bool NeedsStartupRename(string registered)
    {
        if (string.IsNullOrWhiteSpace(registered))
            return false;
        var path = registered.Trim().Trim('"');
        return path.EndsWith(Path.DirectorySeparatorChar + "Hana-FX.exe", StringComparison.OrdinalIgnoreCase);
    }

    private void MigrateStartupPath()
    {
        try
        {
            using (var key = Registry.CurrentUser.OpenSubKey(RunKey, true))
                if (key != null && NeedsStartupRename(key.GetValue(StartupName) as string))
                    key.SetValue(StartupName, exePath);
        }
        catch (System.Security.SecurityException) { }
        catch (UnauthorizedAccessException) { }
        catch (IOException) { }
    }

    internal bool StartupEnabled()
    {
        try
        {
            using (var key = Registry.CurrentUser.OpenSubKey(RunKey))
                return key != null && string.Equals(key.GetValue(StartupName) as string, exePath, StringComparison.OrdinalIgnoreCase);
        }
        catch (System.Security.SecurityException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    internal void ToggleStartup(Window owner, MenuItem item)
    {
        try
        {
            using (var key = Registry.CurrentUser.CreateSubKey(RunKey))
            {
                if (item.IsChecked)
                    key.SetValue(StartupName, exePath);
                else
                    key.DeleteValue(StartupName, false);
            }
        }
        catch (Exception error)
        {
            item.IsChecked = StartupEnabled();
            MessageBox.Show(owner, error.Message, "자동 실행 설정 실패");
        }
    }

    internal void Quit()
    {
        if (quitting)
            return;
        quitting = true;
        Save();
        app.Shutdown();
    }

    internal void CardClosed(Card card)
    {
        if (cards.Contains(card))
            Quit();
    }

    internal int Run(Action<WidgetApp, List<Card>> test = null, EventWaitHandle showSignal = null)
    {
        // 메뉴 처리 중 예상하지 못한 오류가 나도 위젯 전체가 꺼지지 않게 합니다.
        app.DispatcherUnhandledException += (sender, args) =>
        {
            args.Handled = true;
            MessageBox.Show(args.Exception.Message, "환율 위젯 오류");
        };
        TaskScheduler.UnobservedTaskException += (sender, args) => args.SetObserved();
        if (showSignal != null)
            ThreadPool.RegisterWaitForSingleObject(showSignal, (state, timedOut) =>
                app.Dispatcher.BeginInvoke(new Action(BringToFront)), null, Timeout.Infinite, false);
        Save();
        foreach (var entry in settings.Cards)
            Show(entry);
        if (test != null)
            app.Dispatcher.BeginInvoke(new Action(() => test(this, cards)), DispatcherPriority.ApplicationIdle);
        return app.Run();
    }

    [STAThread]
    public static int Main(string[] args)
    {
        try
        {
            using (var single = new Mutex(false, MutexName))
            {
                bool owns;
                try { owns = single.WaitOne(0); }
                catch (AbandonedMutexException) { owns = true; }
                if (!owns)
                {
                    // 이미 실행 중이면 새 창을 만들지 않고 기존 위젯을 앞으로 가져옵니다.
                    EventWaitHandle running;
                    if (EventWaitHandle.TryOpenExisting(ShowEventName, out running))
                        using (running) running.Set();
                    return 0;
                }
                try
                {
                    var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                        "GodaGlobal.HanaFxWidget");
                    using (var show = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName))
                    {
                        var app = new WidgetApp(folder);
                        app.MigrateStartupPath();
                        return app.Run(null, show);
                    }
                }
                finally { single.ReleaseMutex(); }
            }
        }
        catch (Exception error)
        {
            MessageBox.Show("환율 위젯을 열 수 없습니다.\n" + error.Message, "실행 오류");
            return 1;
        }
    }
}

internal sealed class Card
{
    private readonly WidgetApp host;
    public readonly CardSettings Settings;
    public readonly Window Window;
    private readonly Border background;
    private readonly TextBlock title;
    private readonly TextBlock rate;
    private readonly TextBlock unit;
    private readonly TextBlock status;
    private readonly Border trendPanel;
    private readonly TextBlock deltaText;
    private readonly Canvas trendChart;
    private readonly TextBlock trendAxis;
    private readonly Dictionary<int, MenuItem> periodItems = new Dictionary<int, MenuItem>();
    private readonly DispatcherTimer timer;
    private readonly MenuItem intervalItem;
    private readonly ContextMenu menu;
    private readonly Dictionary<string, MenuItem> sourceItems = new Dictionary<string, MenuItem>();
    private readonly MenuItem startup;
    private readonly MenuItem remove;
    private readonly MenuItem editPhoto;
    private readonly MenuItem clearPhoto;
    private int revision;
    private bool updating;
    private bool closed;

    internal Card(WidgetApp owner, CardSettings settings, int index)
    {
        host = owner;
        Settings = settings;
        Settings.Source = RateSource.Find(Settings.Source).Id;
        Settings.Period = Array.IndexOf(RateChange.Periods, Settings.Period) >= 0 ? Settings.Period : 1;
        Settings.Minutes = Settings.Minutes >= 1 && Settings.Minutes <= 60 ? Settings.Minutes : 5;
        Settings.OpacityPercent = Math.Min(100, Math.Max(25, Settings.OpacityPercent));
        using (var xaml = Assembly.GetExecutingAssembly().GetManifestResourceStream("Widget.xaml"))
            Window = (Window)XamlReader.Load(xaml);
        background = (Border)Window.FindName("Card");
        title = (TextBlock)Window.FindName("SourceText");
        rate = (TextBlock)Window.FindName("RateText");
        unit = (TextBlock)Window.FindName("UnitText");
        status = (TextBlock)Window.FindName("StatusText");
        trendPanel = (Border)Window.FindName("TrendPanel");
        deltaText = (TextBlock)Window.FindName("DeltaText");
        trendChart = (Canvas)Window.FindName("TrendChart");
        trendAxis = (TextBlock)Window.FindName("TrendAxis");
        var button = (Button)Window.FindName("MenuButton");
        menu = new ContextMenu();
        background.ContextMenu = menu;
        button.Click += (sender, args) =>
        {
            menu.PlacementTarget = button;
            menu.Placement = PlacementMode.Bottom;
            menu.IsOpen = true;
        };
        background.MouseLeftButtonDown += (sender, args) =>
        {
            if (args.ClickCount == 2)
            {
                CopyRate();
                return;
            }
            Window.DragMove();
            StorePosition();
        };

        Position(index);
        Window.Topmost = settings.Topmost;
        Window.Opacity = settings.OpacityPercent / 100.0;
        timer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(EffectiveMinutes()) };
        timer.Tick += (sender, args) => Refresh();
        Window.ContentRendered += (sender, args) => { timer.Start(); Refresh(); };
        Window.Closed += (sender, args) => { closed = true; timer.Stop(); host.CardClosed(this); };

        Option(menu, "지금 새로고침", Refresh);
        intervalItem = Option(menu, IntervalLabel(), EditInterval);
        var sources = new MenuItem { Header = "환율 출처 변경" };
        var add = new MenuItem { Header = "새 위젯 추가" };
        foreach (var entry in RateSource.All)
        {
            var source = entry;
            sourceItems[source.Id] = Option(sources, source.MenuName, () => ChangeSource(source));
            sourceItems[source.Id].IsCheckable = true;
            Option(add, source.MenuName, () => host.Add(source));
        }
        menu.Items.Add(sources);
        menu.Items.Add(add);
        var changeDisplay = new MenuItem { Header = "등락 및 그래프" };
        var showNumbers = Option(changeDisplay, "등락 숫자 표시", null);
        showNumbers.IsCheckable = true;
        showNumbers.IsChecked = Settings.ShowDelta;
        showNumbers.Click += (sender, args) => { Settings.ShowDelta = showNumbers.IsChecked; ApplyTrendSettings(); };
        var showChart = Option(changeDisplay, "그래프 표시", null);
        showChart.IsCheckable = true;
        showChart.IsChecked = Settings.ShowChart;
        showChart.Click += (sender, args) => { Settings.ShowChart = showChart.IsChecked; ApplyTrendSettings(); };
        changeDisplay.Items.Add(new Separator());
        foreach (var period in RateChange.Periods)
        {
            int selected = period;
            var item = Option(changeDisplay, RateChange.Period(selected) + " 비교", () =>
            {
                Settings.Period = selected;
                ApplyTrendSettings();
            });
            item.IsCheckable = true;
            periodItems.Add(period, item);
        }
        Option(changeDisplay, "미리보기로 설정…", () =>
        {
            if (Editors.TrendDisplay(Window, Settings, CompareTrend, ObservedTrend, MissingTrend))
            {
                showNumbers.IsChecked = Settings.ShowDelta;
                showChart.IsChecked = Settings.ShowChart;
                ApplyTrendSettings();
            }
        });
        menu.Items.Add(changeDisplay);
        Option(menu, "환산 계산기…", () => Editors.Calculator(Window, CurrentSource, Settings.Quote));
        Option(menu, "환율 숫자 복사 (더블클릭)", CopyRate);
        Option(menu, "은행 7곳 비교 (USD)…", () => BankComparison.Show(Window, host));
        Option(menu, "현재 출처 열기", () => WidgetApp.OpenLink(Window, CurrentSource.Link));
        MenuItem keyItem = Option(menu, "서울외국환 인증키 설정…", () => host.SetApiKey(Window));

        menu.Items.Add(new Separator());
        Option(menu, "투명도 조절…", () => Editors.Opacity(Window, Settings, host.Save));
        var photos = new MenuItem { Header = "배경 사진" };
        Option(photos, "사진 선택…", () => EditBackground(true));
        // 예시 배경은 고양이 / 강아지 / 명소 묶음으로 나눠 보여 줍니다.
        var samples = new MenuItem { Header = "예시 배경" };
        var groups = new Dictionary<string, MenuItem>();
        foreach (var entry in Editors.Samples)
        {
            var sample = entry;
            MenuItem group;
            if (!groups.TryGetValue(sample.Category, out group))
            {
                group = new MenuItem { Header = sample.Category };
                groups.Add(sample.Category, group);
                samples.Items.Add(group);
            }
            Option(group, sample.Name + "…", () => EditBackground(true, sample));
        }
        photos.Items.Add(samples);
        editPhoto = Option(photos, "사진 확대·위치 조절…", () => EditBackground(false));
        clearPhoto = Option(photos, "사진 지우기", () =>
        {
            var old = Settings.Photo;
            Settings.Photo = null;
            ApplyPhoto();
            host.Save();
            host.RemovePhoto(old);
        });
        menu.Items.Add(photos);

        var pin = Option(menu, "항상 위에 표시", null);
        pin.IsCheckable = true;
        pin.IsChecked = Window.Topmost;
        pin.Click += (sender, args) =>
        {
            Window.Topmost = Settings.Topmost = pin.IsChecked;
            host.Save();
        };
        startup = Option(menu, "Windows 로그인 시 자동 실행", null);
        startup.IsCheckable = true;
        startup.Click += (sender, args) => host.ToggleStartup(Window, startup);
        Option(menu, "조회 상태 복사", () => WidgetApp.CopyText(Window, title.Text + "\n" + rate.Text + " " + unit.Text + "\n" +
            status.Text + "\n" + Convert.ToString(status.ToolTip) + (rate.ToolTip == null ? "" : "\n" + rate.ToolTip)));
        Option(menu, "위젯 위치 정렬", host.Arrange);
        menu.Items.Add(new Separator());
        remove = Option(menu, "이 위젯 제거", () => host.Remove(this));
        Option(menu, "모두 닫기", host.Quit);
        menu.Opened += (sender, args) =>
        {
            startup.IsChecked = host.StartupEnabled();
            remove.IsEnabled = host.CanRemove;
            editPhoto.IsEnabled = clearPhoto.IsEnabled = Settings.Photo != null;
            keyItem.Visibility = CurrentSource.Id == RateSource.SeoulId ? Visibility.Visible : Visibility.Collapsed;
        };
        ApplyPhoto();
        UpdateSourceLabel();
        DisplayQuote();
    }

    private RateSource CurrentSource { get { return RateSource.Find(Settings.Source); } }

    private static MenuItem Option(ItemsControl parent, string heading, Action action)
    {
        var item = new MenuItem { Header = heading };
        if (action != null)
            item.Click += (sender, args) => action();
        parent.Items.Add(item);
        return item;
    }

    private void CopyRate()
    {
        var quote = Settings.Quote;
        if (quote == null)
            return;
        var text = quote.Rate.ToString("0.00", CultureInfo.InvariantCulture);
        if (!WidgetApp.CopyText(Window, text))
            return;
        // 복사됐다는 표시를 잠깐 보여준 뒤 원래 상태 문구로 돌립니다.
        status.Text = "복사됨 · " + text;
        var restore = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
        restore.Tick += (sender, args) =>
        {
            restore.Stop();
            if (!closed && Settings.Quote != null && status.Text == "복사됨 · " + text)
                status.Text = FormatStatus(Settings.Quote);
        };
        restore.Start();
    }

    internal void ResetPosition(int index)
    {
        Settings.Left = Settings.Top = null;
        Position(index);
    }

    internal void BringToFront()
    {
        if (closed)
            return;
        Window.Show();
        // Topmost를 잠깐 켰다 꺼서 다른 창 위로 올린 뒤 사용자의 설정으로 되돌립니다.
        Window.Topmost = true;
        Window.Topmost = Settings.Topmost;
    }

    private int EffectiveMinutes()
    {
        return Settings.Period < 0 && (Settings.ShowDelta || Settings.ShowChart) &&
            CurrentSource.Id != RateSource.SeoulId ? 1 : Settings.Minutes;
    }

    private string IntervalLabel()
    {
        var effective = EffectiveMinutes();
        return effective == Settings.Minutes ? "조회 간격… (" + effective + "분)"
            : "조회 간격… (단기 등락 1분)";
    }

    private void UpdateInterval()
    {
        var interval = TimeSpan.FromMinutes(EffectiveMinutes());
        if (timer.Interval == interval)
            return;
        var enabled = timer.IsEnabled;
        timer.Stop();
        timer.Interval = interval;
        if (enabled) timer.Start();
    }


    private void EditInterval()
    {
        var field = new TextBox
        {
            Text = Settings.Minutes.ToString(CultureInfo.InvariantCulture),
            Margin = new Thickness(0, 8, 0, 8),
            MaxLength = 2
        };
        field.SelectAll();
        int minutes = Settings.Minutes;
        if (!Editors.Prompt(Window, "조회 간격", "1~60 사이의 분 단위 숫자를 입력하세요.", field,
            () => int.TryParse(field.Text, out minutes) && minutes >= 1 && minutes <= 60
                ? null : "1~60 사이의 정수를 입력해 주세요."))
            return;
        Settings.Minutes = minutes;
        intervalItem.Header = IntervalLabel();
        UpdateInterval();
        host.Save();
    }

    private void Position(int index)
    {
        var area = SystemParameters.WorkArea;
        var step = Window.Height + 10;
        var slots = Math.Max(1, (int)((area.Height - 30) / step));
        var x = Settings.Left ?? area.Right - Window.Width - 18 - (index / slots) * (Window.Width + 10);
        var y = Settings.Top ?? area.Top + 18 + (index % slots) * step;
        var left = SystemParameters.VirtualScreenLeft;
        var top = SystemParameters.VirtualScreenTop;
        Window.Left = Math.Max(left, Math.Min(x, left + SystemParameters.VirtualScreenWidth - Window.Width));
        Window.Top = Math.Max(top, Math.Min(y, top + SystemParameters.VirtualScreenHeight - Window.Height));
        Settings.Left = Window.Left;
        Settings.Top = Window.Top;
    }

    private void StorePosition()
    {
        Settings.Left = Window.Left;
        Settings.Top = Window.Top;
        host.Save();
    }

    private void EditBackground(bool chooseFile, Editors.Sample sample = null)
    {
        try
        {
            if (Editors.Photo(Window, host, Settings, chooseFile, sample))
            {
                ApplyPhoto();
                host.Save();
            }
        }
        catch (Exception error) { MessageBox.Show(Window, error.Message, "배경 사진 적용 실패"); }
    }

    private void ApplyPhoto()
    {
        background.Background = Editors.Background(host.PhotoPath(Settings.Photo), Settings.Zoom, Settings.CropX, Settings.CropY);
    }

    private void ChangeSource(RateSource source)
    {
        if (Settings.Source != source.Id)
        {
            Settings.Source = source.Id;
            Settings.Quote = null;
            Settings.BankHistory = null;
            revision++;
            host.Save();
        }
        UpdateSourceLabel();
        UpdateInterval();
        intervalItem.Header = IntervalLabel();
        DisplayQuote();
        Refresh();
    }

    private void UpdateSourceLabel()
    {
        var source = CurrentSource;
        title.Text = source.Currency + " / KRW · " + (source.Id == RateSource.ShinhanId ? "네이버 · 신한은행" : source.Name);
        title.ToolTip = source.MenuName;
        Window.Title = title.Text + " 환율";
        unit.Text = source.UnitLabel;
        foreach (var item in sourceItems)
            item.Value.IsChecked = item.Key == source.Id;
    }

    private void DisplayQuote()
    {
        var quote = Settings.Quote;
        rate.Text = quote == null ? "—" : quote.Rate.ToString("N2", CultureInfo.InvariantCulture);
        status.Text = quote == null ? "환율 조회 중…" : FormatStatus(quote);
        status.ToolTip = quote == null ? null : status.Text + " (한국 시간) · " + CurrentSource.MenuName;
        rate.ToolTip = quote == null ? null : Editors.DetailText(quote);
        RefreshTrend();
    }

    private void ApplyTrendSettings()
    {
        UpdateInterval();
        intervalItem.Header = IntervalLabel();
        RefreshTrend();
        host.Save();
    }

    private RateChange CompareTrend(int period)
    {
        var source = CurrentSource;
        var quote = Settings.Quote;
        if (period < 0)
        {
            if (source.Id == RateSource.SeoulId)
                return null;
            var observed = host.Observations(source.Id);
            var latest = observed == null || observed.Count == 0 ? null : observed[observed.Count - 1];
            if (latest == null || DateTimeOffset.UtcNow.ToUnixTimeSeconds() - latest.Time > 180)
                return null;
            return RateChange.ComputeMinute(observed, latest, -period, "위젯 관측");
        }

        var history = quote != null && quote.History != null && quote.History.Count > 0
            ? quote.History : Settings.BankHistory;
        var comparison = RateChange.Compute(quote, history, period);
        if (comparison != null)
            comparison.DataLabel = ReferenceLabel(source, quote);
        return comparison;
    }

    private static string ReferenceLabel(RateSource source, Quote quote)
    {
        return quote.History == null || quote.History.Count == 0 ? "위젯에 기록한 일별 환율" : "네이버 일별 매매기준율";
    }

    private RateChange ObservedTrend()
    {
        return RateChange.Observations(host.Observations(CurrentSource.Id));
    }

    private string MissingTrend(int period)
    {
        if (period < 0 && CurrentSource.Id == RateSource.SeoulId)
            return "서울외국환중개는 일별 기준율입니다.";
        var observed = host.Observations(CurrentSource.Id);
        if (period < 0 && observed != null && observed.Count > 0)
            return RateChange.Period(period) + " 전 관측값 없음";
        if (Settings.Quote == null && CurrentSource.Id == RateSource.SeoulId && !host.HasKey)
            return "서울외국환 인증키가 필요합니다.";
        return Settings.Quote == null ? "조회에 성공하면 비교를 시작합니다."
            : RateChange.Period(period) + " 비교 기준값 없음";
    }

    private void RefreshTrend()
    {
        foreach (var item in periodItems)
            item.Value.IsChecked = item.Key == Settings.Period;
        trendPanel.Visibility = Settings.ShowDelta || Settings.ShowChart ? Visibility.Visible : Visibility.Collapsed;
        trendChart.Children.Clear();
        trendChart.Visibility = trendAxis.Visibility = Visibility.Collapsed;
        deltaText.Visibility = Visibility.Visible;
        deltaText.ToolTip = null;
        if (trendPanel.Visibility == Visibility.Collapsed)
            return;

        var change = CompareTrend(Settings.Period);
        if (change == null)
        {
            deltaText.Text = MissingTrend(Settings.Period);
            var observed = Settings.ShowChart ? ObservedTrend() : null;
            if (observed != null)
            {
                observed.Draw(trendChart, trendAxis);
                trendAxis.Text = "위젯 관측 " + trendAxis.Text;
                trendChart.Visibility = trendAxis.Visibility = Visibility.Visible;
            }
            return;
        }

        deltaText.Text = change.Label(Settings.Period);
        deltaText.ToolTip = "비교 기준 " + change.Baseline.Day + " · " +
            change.Baseline.Rate.ToString("N2", CultureInfo.InvariantCulture) + "원 (" + change.DataLabel + ")";
        deltaText.Visibility = Settings.ShowDelta ? Visibility.Visible : Visibility.Collapsed;
        if (Settings.ShowChart)
        {
            change.Draw(trendChart, trendAxis);
            if (change.Timed) trendAxis.Text = change.DataLabel + " " + trendAxis.Text;
            trendChart.Visibility = trendAxis.Visibility = Visibility.Visible;
        }
    }

    private string FormatStatus(Quote quote)
    {
        if (string.IsNullOrEmpty(quote.Published))
            return "최근 조회값";
        if (quote.Published.StartsWith("조회 "))
            return quote.Published;
        return (CurrentSource.Id == RateSource.SeoulId ? "기준일 " : "고시 ") + quote.Published;
    }

    internal void RefreshAfterKeyChange()
    {
        if (CurrentSource.Id != RateSource.SeoulId)
            return;
        revision++;
        Refresh();
    }

    private async void Refresh()
    {
        if (updating || closed)
            return;
        var source = CurrentSource;
        if (source.Id == RateSource.SeoulId && !host.HasKey)
        {
            status.Text = "인증키 필요 · ⋯ 메뉴에서 설정";
            status.ToolTip = "한국수출입은행 환율 API 인증키가 필요합니다.";
            RefreshTrend();
            return;
        }

        updating = true;
        var requestRevision = revision;
        var cached = Settings.Quote;
        if (cached == null)
            DisplayQuote();
        try
        {
            var result = await host.Fetch(source, cached);
            if (closed || revision != requestRevision)
                return;
            Settings.Quote = result ?? cached;
            if (Settings.Quote == null)
                throw new InvalidDataException("이 출처의 USD 환율이 없습니다.");
            if (result != null)
                host.RecordObservation(source.Id, result.Rate, DateTimeOffset.UtcNow.ToUnixTimeSeconds());
            Settings.BankHistory = RateChange.Record(Settings.BankHistory, Settings.Quote);
            DisplayQuote();
            host.Save();
        }
        catch (Exception error)
        {
            if (closed || revision != requestRevision)
                return;
            var cause = error is WebException ? "연결 실패" : "조회 실패";
            status.Text = cached == null ? cause + " · 자동 조회 " + EffectiveMinutes() + "분 간격"
                : FormatStatus(cached) + " · " + cause;
            status.ToolTip = error.Message;
            RefreshTrend();
        }
        finally
        {
            updating = false;
            if (!closed && revision != requestRevision)
                Refresh();
        }
    }
}
