using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        using var json = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "product.json")));
        var id = json.RootElement.GetProperty("id").GetString();
        int version = json.RootElement.GetProperty("version").GetInt32();
        bool valid = false;
        if (Console.IsInputRedirected)
        {
            var addr = Console.ReadLine();
            var ticket = Console.ReadLine();
            if (!string.IsNullOrEmpty(ticket) && Uri.TryCreate(addr, UriKind.Absolute, out var uri) && uri.IsLoopback && uri.Scheme == "http")
            {
                using var http = new HttpClient(new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false });
                valid = http.PostAsync(addr + "redeem/" + id, new StringContent(ticket)).GetAwaiter().GetResult().IsSuccessStatusCode;
            }
        }
        if (id == "summit" && !valid)
            return 5;
        if (args.Contains("--hold"))
            Thread.Sleep(2500);
        if (args.Contains("--smoke"))
            return 0;
        var panel = new StackPanel { Margin = new Thickness(32) };
        var win = new Window { Title = "Paul’s Picture  /  Local test", Width = 640, Height = 380, Background = new SolidColorBrush(Color.FromRgb(9, 22, 38)), Foreground = Brushes.White, Content = panel };
        panel.Children.Add(new TextBlock { Text = $"{id?.ToUpperInvariant()}   /   1.{version - 1}.0", FontSize = 30, Foreground = Brushes.Turquoise });
        panel.Children.Add(new TextBlock { Text = $"\n{DateTime.Now:T}    •    {(valid ? "Verified demo session" : "Guest")}\n\n{AppContext.BaseDirectory}", TextWrapping = TextWrapping.Wrap });
        if (id == "tools")
        {
            var button = new Button { Content = "Inspect a local image", Margin = new Thickness(0, 20, 0, 10), Height = 36 };
            panel.Children.Add(button);
            var result = new TextBlock();
            panel.Children.Add(result);
            button.Click += (_, _) =>
            {
                var pick = new Microsoft.Win32.OpenFileDialog { Filter = "Images|*.jpg;*.jpeg;*.png;*.bmp" };
                if (pick.ShowDialog() != true)
                    return;
                try
                {
                    using var f = File.OpenRead(pick.FileName);
                    var image = BitmapFrame.Create(f);
                    result.Text = $"{image.PixelWidth} × {image.PixelHeight} px   •   {f.Length:N0} bytes";
                }
                catch { result.Text = "Cannot read image"; }
            };
        }
        new Application().Run(win);
        return 0;
    }
}
