using System;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

internal static class Editors
{
    private const double PreviewWidth = 370;
    private const double CardWidth = 258;
    private const double CardHeight = 112;
    private static readonly Brush BaseColor = new SolidColorBrush(Color.FromArgb(184, 25, 36, 51));

    public static bool Prompt(Window owner, string title, string details, Control field,
        Func<string> validate, string helpPage = null)
    {
        var panel = new StackPanel();
        panel.Children.Add(new TextBlock { Text = details, TextWrapping = TextWrapping.Wrap });
        panel.Children.Add(field);
        if (helpPage != null)
        {
            var help = new Button { Content = "인증키 발급 안내 열기", HorizontalAlignment = HorizontalAlignment.Left };
            help.Click += (sender, args) => WidgetApp.OpenLink(owner, helpPage);
            panel.Children.Add(help);
        }
        var dialog = Dialog(owner, title, panel, validate);
        dialog.Loaded += (sender, args) => field.Focus();
        return dialog.ShowDialog() == true;
    }

    /// <summary>환율 숫자에 마우스를 올렸을 때 보이는 송금·현찰 환율.</summary>
    public static string DetailText(Quote quote)
    {
        if (quote == null || !quote.HasDetails)
            return "매매기준율";
        var lines = new System.Text.StringBuilder("매매기준율 " + Money(quote.Rate));
        AddDetail(lines, "송금 보낼 때", quote.Send);
        AddDetail(lines, "송금 받을 때", quote.Receive);
        AddDetail(lines, "현찰 살 때", quote.CashBuy);
        AddDetail(lines, "현찰 팔 때", quote.CashSell);
        lines.Append("\n(네이버 일별 표 기준 · 더블클릭하면 매매기준율 복사)");
        return lines.ToString();
    }

    private static void AddDetail(System.Text.StringBuilder lines, string name, decimal value)
    {
        if (value > 0)
            lines.Append("\n" + name + " " + Money(value));
    }

    private static string Money(decimal value)
    {
        return value.ToString("N2", System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>외화 ↔ 원화 환산. 매매기준율과 (있으면) 송금·현찰 환율 중에서 고를 수 있습니다.</summary>
    public static void Calculator(Window owner, RateSource source, Quote quote)
    {
        if (quote == null || quote.Rate <= 0)
        {
            MessageBox.Show(owner, "환율을 먼저 조회한 뒤 사용해 주세요.", "환산 계산기");
            return;
        }
        var culture = System.Globalization.CultureInfo.InvariantCulture;
        var panel = new StackPanel();
        panel.Children.Add(new TextBlock { Text = "적용 환율", Margin = new Thickness(0, 0, 0, 3) });
        var rateChoice = new ComboBox { Margin = new Thickness(0, 0, 0, 10) };
        Action<string, decimal> addRate = (name, value) =>
        {
            if (value > 0)
                rateChoice.Items.Add(new ComboBoxItem { Content = name + "  " + Money(value) + "원", Tag = value });
        };
        addRate("매매기준율", quote.Rate);
        addRate("송금 받을 때", quote.Receive);
        addRate("송금 보낼 때", quote.Send);
        addRate("현찰 살 때", quote.CashBuy);
        addRate("현찰 팔 때", quote.CashSell);
        rateChoice.SelectedIndex = 0;
        panel.Children.Add(rateChoice);

        var foreignName = source.Unit == 1 ? source.Currency : source.Currency + " (" + source.Unit + "단위 고시)";
        var direction = new ComboBox { Margin = new Thickness(0, 0, 0, 10) };
        direction.Items.Add(new ComboBoxItem { Content = foreignName + " → 원화" });
        direction.Items.Add(new ComboBoxItem { Content = "원화 → " + source.Currency });
        direction.SelectedIndex = 0;
        panel.Children.Add(new TextBlock { Text = "방향", Margin = new Thickness(0, 0, 0, 3) });
        panel.Children.Add(direction);

        panel.Children.Add(new TextBlock { Text = "금액", Margin = new Thickness(0, 0, 0, 3) });
        var amount = new TextBox { Text = "1000", FontSize = 15, Padding = new Thickness(4, 2, 4, 2) };
        AutomationName(amount, "금액");
        panel.Children.Add(amount);
        var result = new TextBox { IsReadOnly = true, BorderThickness = new Thickness(0), Background = Brushes.Transparent,
            FontSize = 20, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 12, 0, 2), TextWrapping = TextWrapping.Wrap };
        AutomationName(result, "환산 결과");
        var basis = new TextBlock { Foreground = Brushes.DimGray, TextWrapping = TextWrapping.Wrap };
        var copy = new Button { Content = "결과 복사", HorizontalAlignment = HorizontalAlignment.Left,
            Padding = new Thickness(8, 3, 8, 3), Margin = new Thickness(0, 8, 0, 0) };
        panel.Children.Add(result);
        panel.Children.Add(basis);
        panel.Children.Add(copy);

        var plain = "";
        Action update = () =>
        {
            decimal value;
            var text = amount.Text.Replace(",", "").Replace(" ", "");
            var selected = rateChoice.SelectedItem as ComboBoxItem;
            if (selected == null || !decimal.TryParse(text, System.Globalization.NumberStyles.AllowDecimalPoint, culture, out value))
            {
                result.Text = "숫자를 입력해 주세요.";
                basis.Text = "";
                plain = "";
                copy.IsEnabled = false;
                return;
            }
            var rate = (decimal)selected.Tag;
            var perUnit = rate / source.Unit;
            if (direction.SelectedIndex == 0)
            {
                var won = Math.Round(value * perUnit, 0, MidpointRounding.AwayFromZero);
                plain = won.ToString("0", culture);
                result.Text = won.ToString("N0", culture) + " 원";
            }
            else
            {
                var foreign = Math.Round(value / perUnit, 2, MidpointRounding.AwayFromZero);
                plain = foreign.ToString("0.00", culture);
                result.Text = foreign.ToString("N2", culture) + " " + source.Currency;
            }
            basis.Text = "1 " + source.Currency + " = " + perUnit.ToString("N4", culture).TrimEnd('0').TrimEnd('.') +
                "원 기준 · " + (quote.Published ?? "") + " · 실제 거래 금액은 은행 우대율·수수료에 따라 다릅니다.";
            copy.IsEnabled = true;
        };
        amount.TextChanged += (sender, args) => update();
        rateChoice.SelectionChanged += (sender, args) => update();
        direction.SelectionChanged += (sender, args) => update();
        copy.Click += (sender, args) => { if (plain.Length > 0) WidgetApp.CopyText(owner, plain); };
        update();
        var dialog = Dialog(owner, "환산 계산기 · " + source.Currency, panel, null, "닫기", false);
        dialog.Loaded += (sender, args) => { amount.Focus(); amount.SelectAll(); };
        dialog.ShowDialog();
    }

    public static bool TrendDisplay(Window owner, CardSettings settings, Func<int, RateChange> calculate,
        Func<RateChange> observations, Func<int, string> missing)
    {
        var panel = new StackPanel();
        panel.Children.Add(new TextBlock { Text = "비교 기간" });
        var period = new ComboBox { Margin = new Thickness(0, 4, 0, 10) };
        foreach (var value in RateChange.Periods)
            period.Items.Add(new ComboBoxItem { Content = RateChange.Period(value), Tag = value });
        period.SelectedIndex = Array.IndexOf(RateChange.Periods, settings.Period);
        panel.Children.Add(period);

        var showNumbers = new CheckBox { Content = "등락액과 등락률", IsChecked = settings.ShowDelta, Margin = new Thickness(0, 0, 0, 5) };
        var showChart = new CheckBox { Content = "그래프", IsChecked = settings.ShowChart };
        panel.Children.Add(showNumbers);
        panel.Children.Add(showChart);

        var preview = new StackPanel();
        var numbers = new TextBlock { Foreground = Brushes.White, FontSize = 14 };
        var axis = new TextBlock { Foreground = Brushes.LightSteelBlue, HorizontalAlignment = HorizontalAlignment.Center };
        var graph = new Canvas { Width = 224, Height = 60, Margin = new Thickness(0, 5, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Center };
        preview.Children.Add(numbers);
        preview.Children.Add(graph);
        preview.Children.Add(axis);
        var previewLabel = new TextBlock { Text = "미리보기", Margin = new Thickness(0, 12, 0, 4) };
        panel.Children.Add(previewLabel);
        panel.Children.Add(new Border { Background = new SolidColorBrush(Color.FromRgb(25, 36, 51)),
            CornerRadius = new CornerRadius(9), Padding = new Thickness(11), Child = preview });

        Func<int> chosen = () => (int)((ComboBoxItem)period.SelectedItem).Tag;
        Action update = () =>
        {
            var change = calculate(chosen());
            graph.Children.Clear();
            graph.Visibility = axis.Visibility = Visibility.Collapsed;
            numbers.Visibility = Visibility.Visible;

            if (showNumbers.IsChecked != true && showChart.IsChecked != true)
                numbers.Text = "환율 숫자만 표시됩니다.";
            else if (change == null)
            {
                numbers.Text = missing(chosen());
                var observed = showChart.IsChecked == true ? observations() : null;
                if (observed != null)
                {
                    observed.Draw(graph, axis);
                    axis.Text = "위젯 관측 " + axis.Text;
                    graph.Visibility = axis.Visibility = Visibility.Visible;
                }
            }
            else
            {
                numbers.Text = change.Label(chosen());
                numbers.Visibility = showNumbers.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
                if (showChart.IsChecked == true)
                {
                    change.Draw(graph, axis);
                    if (change.Timed) axis.Text = change.DataLabel + " " + axis.Text;
                    graph.Visibility = axis.Visibility = Visibility.Visible;
                }
            }
        };
        period.SelectionChanged += (sender, args) => update();
        showNumbers.Checked += (sender, args) => update();
        showNumbers.Unchecked += (sender, args) => update();
        showChart.Checked += (sender, args) => update();
        showChart.Unchecked += (sender, args) => update();
        update();
        if (Dialog(owner, "등락 및 그래프 설정", panel).ShowDialog() != true)
            return false;
        settings.Period = chosen();
        settings.ShowDelta = showNumbers.IsChecked == true;
        settings.ShowChart = showChart.IsChecked == true;
        return true;
    }

    public static void Opacity(Window owner, CardSettings settings, Action save)
    {
        var panel = new StackPanel();
        var label = new TextBlock { Margin = new Thickness(0, 0, 0, 8) };
        var slider = new Slider {
            Minimum = 25, Maximum = 100, Value = settings.OpacityPercent,
            TickFrequency = 1, IsSnapToTickEnabled = true
        };
        var initial = owner.Opacity;
        label.Text = "불투명도 " + (int)slider.Value + "%";
        slider.ValueChanged += (sender, args) =>
        {
            owner.Opacity = slider.Value / 100;
            label.Text = "불투명도 " + (int)slider.Value + "%";
        };
        panel.Children.Add(label);
        panel.Children.Add(slider);
        if (Dialog(owner, "투명도 조절", panel).ShowDialog() == true)
        {
            settings.OpacityPercent = (int)slider.Value;
            save();
        }
        else
            owner.Opacity = initial;
    }

    /// <summary>
    /// 실행 파일에 넣어 둔 예시 배경 사진 (samples 폴더, CC0 사진 · 출처는 samples/CREDITS.md).
    /// 확대·위치 기본값은 동물 얼굴이나 명소가 환율 숫자 오른쪽에 잘 보이도록 맞춘 값입니다.
    /// </summary>
    public sealed class Sample
    {
        public readonly string Category, Id, Name;
        public readonly double Zoom, X, Y;
        public Sample(string category, string id, string name, double zoom, double x, double y)
        {
            Category = category; Id = id; Name = name; Zoom = zoom; X = x; Y = y;
        }
    }

    public static readonly Sample[] Samples = {
        new Sample("고양이", "cat-black-rock", "바위 위 검은 고양이", 2.6, 0.17, 0.59),
        new Sample("고양이", "cat-tabby-floor", "초록 눈 고등어 고양이", 1.5, 0, 0.22),
        new Sample("고양이", "cat-calico", "누워 있는 삼색 고양이", 1.35, 0, 0.77),
        new Sample("고양이", "cat-window", "창밖 보는 아기 고양이", 1.45, 0, 0.33),
        new Sample("고양이", "cat-white-branch", "나무 사이 흰 고양이", 1.4, 0, 0.37),
        new Sample("강아지", "dog-fluffy-field", "들판의 복슬 강아지", 1.4, 0, 0.46),
        new Sample("강아지", "dog-golden-eyes", "오드아이 강아지", 1.1, 0, 0.2),
        new Sample("강아지", "dog-hat", "모자 쓴 닥스훈트", 1.4, 0, 0.39),
        new Sample("명소", "place-new-york-night", "뉴욕 맨해튼 야경", 1.3, 0.19, 0.43),
        new Sample("명소", "place-tokyo-tower", "도쿄타워 야경", 1.0, 0.5, 0.38),
        new Sample("명소", "place-neuschwanstein", "독일 노이슈반슈타인성", 1.0, 0.5, 0.28),
        new Sample("명소", "place-pisa", "이탈리아 피사의 사탑", 1.0, 0.5, 0.35),
        new Sample("명소", "place-bangkok-palace", "태국 방콕 왕궁", 1.0, 0.5, 0.38)
    };

    public static bool Photo(Window owner, WidgetApp app, CardSettings settings, bool chooseFile, Sample sample = null)
    {
        string sourcePath = app.PhotoPath(settings.Photo);
        BitmapSource photo = null;
        if (sample != null)
        {
            using (var input = System.Reflection.Assembly.GetExecutingAssembly().GetManifestResourceStream("Samples." + sample.Id + ".jpg"))
            {
                if (input == null)
                    throw new FileNotFoundException("예시 배경을 찾을 수 없습니다: " + sample.Name);
                photo = LoadPhoto(input);
            }
            chooseFile = true;
        }
        else if (chooseFile)
        {
            var picker = new OpenFileDialog()
            {
                Title = "배경 사진 선택",
                Filter = "사진|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff"
            };
            if (picker.ShowDialog(owner) != true)
                return false;
            sourcePath = picker.FileName;
        }
        if (photo == null)
            photo = LoadPhoto(sourcePath);
        var panel = new StackPanel();
        var preview = new Border
        {
            Width = PreviewWidth,
            Height = PreviewWidth * CardHeight / CardWidth,
            CornerRadius = new CornerRadius(12),
            Margin = new Thickness(0, 0, 0, 10)
        };
        preview.Child = new TextBlock {
            Text = "USD / KRW\n1,400.00 원", Margin = new Thickness(16),
            Foreground = Brushes.White, FontSize = 23, FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false
        };
        panel.Children.Add(preview);
        var zoom = SliderRow(panel, "확대", 1, 5, sample != null ? sample.Zoom : chooseFile ? 1 : settings.Zoom);
        var x = SliderRow(panel, "좌우 위치", 0, 1, sample != null ? sample.X : chooseFile ? 0.5 : settings.CropX);
        var y = SliderRow(panel, "상하 위치", 0, 1, sample != null ? sample.Y : chooseFile ? 0.5 : settings.CropY);
        Action redraw = () =>
        {
            preview.Background = Crop(photo, zoom.Value, x.Value, y.Value);
        };
        zoom.ValueChanged += (sender, args) => redraw();
        x.ValueChanged += (sender, args) => redraw();
        y.ValueChanged += (sender, args) => redraw();
        redraw();
        if (Dialog(owner, "배경 사진 자르기", panel).ShowDialog() != true)
            return false;

        if (chooseFile)
        {
            var previous = settings.Photo;
            var name = Guid.NewGuid().ToString("N") + ".png";
            var outputPath = app.PhotoPath(name);
            Directory.CreateDirectory(Path.GetDirectoryName(outputPath));
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(photo));
            var pending = outputPath + ".tmp";
            using (var output = new FileStream(pending, FileMode.CreateNew, FileAccess.Write))
                encoder.Save(output);
            File.Move(pending, outputPath);
            settings.Photo = name;
            app.Save();
            app.RemovePhoto(previous);
        }
        settings.Zoom = zoom.Value;
        settings.CropX = x.Value;
        settings.CropY = y.Value;
        return true;
    }

    private static Slider SliderRow(Panel panel, string name, double minimum, double maximum, double value)
    {
        panel.Children.Add(new TextBlock { Text = name, Margin = new Thickness(0, 3, 0, 1) });
        var slider = new Slider { Minimum = minimum, Maximum = maximum, Value = value, Margin = new Thickness(0, 0, 0, 4) };
        AutomationName(slider, name);
        panel.Children.Add(slider);
        return slider;
    }

    private static void AutomationName(Control control, string name)
    {
        System.Windows.Automation.AutomationProperties.SetName(control, name);
    }

    private static Window Dialog(Window owner, string title, StackPanel panel, Func<string> validate = null,
        string okText = "적용", bool showCancel = true)
    {
        panel.Margin = new Thickness(18);
        var dialog = new Window {
            Title = title, Owner = owner, Width = 415, SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false, Topmost = owner.Topmost, Content = panel
        };
        var error = new TextBlock { Foreground = Brushes.Firebrick, Visibility = Visibility.Collapsed, TextWrapping = TextWrapping.Wrap };
        panel.Children.Add(error);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 14, 0, 0) };
        var save = new Button { Content = okText, MinWidth = 80, Padding = new Thickness(8, 4, 8, 4), IsDefault = showCancel };
        var cancel = new Button { Content = "취소", MinWidth = 80, Padding = new Thickness(8, 4, 8, 4),
            Margin = new Thickness(8, 0, 0, 0), IsCancel = true };
        save.Click += (sender, args) =>
        {
            var message = validate == null ? null : validate();
            if (message == null)
                dialog.DialogResult = true;
            else
            {
                error.Text = message;
                error.Visibility = Visibility.Visible;
            }
        };
        buttons.Children.Add(save);
        if (showCancel)
            buttons.Children.Add(cancel);
        else
            dialog.PreviewKeyDown += (sender, args) =>
            {
                if (args.Key == System.Windows.Input.Key.Escape)
                    dialog.Close();
            };
        panel.Children.Add(buttons);
        return dialog;
    }

    public static Brush Background(string imagePath, double zoom, double x, double y)
    {
        if (imagePath == null || !File.Exists(imagePath))
            return BaseColor;
        try { return Crop(LoadPhoto(imagePath), zoom, x, y); }
        catch (IOException) { return BaseColor; }
        catch (UnauthorizedAccessException) { return BaseColor; }
        catch (NotSupportedException) { return BaseColor; }
        catch (FormatException) { return BaseColor; }
    }

    private static BitmapSource LoadPhoto(string path)
    {
        var file = new FileInfo(path);
        if (file.Length > 32L * 1024 * 1024)
            throw new IOException("32MB 이하의 사진을 선택해 주세요.");
        using (var input = file.OpenRead())
            return LoadPhoto(input);
    }

    private static BitmapSource LoadPhoto(Stream input)
    {
        var frame = BitmapDecoder.Create(input, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None).Frames[0];
        int width = frame.PixelWidth;
        int height = frame.PixelHeight;
        if (width <= 0 || height <= 0)
            throw new FormatException("사진 크기를 읽을 수 없습니다.");
        input.Position = 0;
        var photo = new BitmapImage();
        photo.BeginInit();
        photo.CacheOption = BitmapCacheOption.OnLoad;
        if (Math.Max(width, height) > 1600)
        {
            if (width >= height)
                photo.DecodePixelWidth = 1600;
            else
                photo.DecodePixelHeight = 1600;
        }
        photo.StreamSource = input;
        photo.EndInit();
        photo.Freeze();
        return photo;
    }

    public static Brush Crop(BitmapSource photo, double zoom, double x, double y)
    {
        var target = new Rect(0, 0, CardWidth, CardHeight);
        var scale = Math.Max(CardWidth / photo.PixelWidth, CardHeight / photo.PixelHeight) * Math.Max(1, zoom);
        var width = photo.PixelWidth * scale;
        var height = photo.PixelHeight * scale;
        var bounds = new Rect((CardWidth - width) * x, (CardHeight - height) * y, width, height);
        var group = new DrawingGroup { ClipGeometry = new RectangleGeometry(target) };
        group.Children.Add(new GeometryDrawing(BaseColor, null, new RectangleGeometry(target)));
        group.Children.Add(new ImageDrawing(photo, bounds));
        var shade = new SolidColorBrush(Color.FromArgb(133, 12, 21, 34));
        group.Children.Add(new GeometryDrawing(shade, null, new RectangleGeometry(target)));
        var brush = new DrawingBrush(group) {
            ViewboxUnits = BrushMappingMode.Absolute, Viewbox = target, Stretch = Stretch.Fill
        };
        brush.Freeze();
        return brush;
    }
}
