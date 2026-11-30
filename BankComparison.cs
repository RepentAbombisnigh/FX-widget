using System;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

internal static class BankComparison
{
    private static readonly CultureInfo Format = CultureInfo.InvariantCulture;

    public static void Show(Window owner, WidgetApp host)
    {
        var view = new GridView();
        view.Columns.Add(Column("은행", "Bank", 150));
        view.Columns.Add(Column("매매기준율 (원 / USD)", "Rate", 160));
        view.Columns.Add(Column("고시·조회 시각 (한국 시간)", "AsOf", 222));
        var rates = new ListView { View = view, Margin = new Thickness(0, 10, 0, 0) };
        var rowStyle = new Style(typeof(ListViewItem));
        rowStyle.Setters.Add(new Setter(FrameworkElement.ToolTipProperty, new Binding("Error")));
        rates.ItemContainerStyle = rowStyle;
        var refresh = new Button { Content = "새로고침", Padding = new Thickness(10, 4, 10, 4),
            HorizontalAlignment = HorizontalAlignment.Right };
        var title = new TextBlock { Text = "국내 은행별 USD 매매기준율", FontSize = 16, FontWeight = FontWeights.SemiBold };
        var header = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(refresh, Dock.Right);
        header.Children.Add(refresh);
        header.Children.Add(title);
        var layout = new DockPanel { Margin = new Thickness(16) };
        DockPanel.SetDock(header, Dock.Top);
        layout.Children.Add(header);
        layout.Children.Add(rates);
        var dialog = new Window { Title = "은행 7곳 환율 비교", Width = 595, Height = 405, MinWidth = 580, MinHeight = 365,
            Owner = owner, WindowStartupLocation = WindowStartupLocation.CenterOwner, Content = layout, ShowInTaskbar = false,
            Topmost = owner.Topmost };

        var banks = RateSource.All.Where(source => source.IsBank).ToArray();
        Func<Task> load = async () =>
        {
            refresh.IsEnabled = false;
            rates.ItemsSource = banks.Select(bank => new Row { Bank = bank.Name, Rate = "—", AsOf = "조회 중…" }).ToArray();
            try
            {
                rates.ItemsSource = await Task.WhenAll(banks.Select(bank => LoadRow(host, bank)));
            }
            finally { refresh.IsEnabled = true; }
        };
        refresh.Click += async (sender, args) => await load();
        dialog.Loaded += async (sender, args) => await load();
        dialog.ShowDialog();
    }

    private static GridViewColumn Column(string label, string property, double width)
    {
        return new GridViewColumn { Header = label, DisplayMemberBinding = new Binding(property), Width = width };
    }

    private static async Task<Row> LoadRow(WidgetApp host, RateSource bank)
    {
        var row = new Row { Bank = bank.Name, Rate = "—" };
        try
        {
            var quote = await host.Fetch(bank, null);
            row.Rate = quote == null ? "—" : quote.Rate.ToString("N2", Format);
            row.AsOf = quote == null ? "고시값 없음" : quote.Published;
        }
        catch (Exception error) { row.AsOf = "조회 실패"; row.Error = error.Message; }
        return row;
    }

    public sealed class Row
    {
        public string Bank { get; set; }
        public string Rate { get; set; }
        public string AsOf { get; set; }
        public string Error { get; set; }
    }
}
