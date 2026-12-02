using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;

namespace FlowDesk;
public sealed class App : Application
{
    [STAThread] public static void Main() => new App().Run(new Desk());
}
public sealed class Desk : Window
{
    static readonly string Root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FlowProxy", "FlowDesk");
    readonly StackPanel panel = new() { Margin = new Thickness(28) };
    readonly TextBox server = Box(""), port = Box("3389"), proxy = Box("127.0.0.1"), proxyPort = Box("1080");
    readonly CheckBox slow = new() { Content = "اینترنت خیلی ضعیف", IsChecked = true }, socks = new() { Content = "اتصال از طریق SOCKS5" };
    readonly TextBlock status = Label("آمادهٔ اتصال", 14);
    readonly Button start = new() { Content = "اتصال به سرور", Padding = new Thickness(12), Margin = new Thickness(0,18,0,8), IsDefault = true };
    Process? client;
    bool closing;
    static TextBlock Label(string s, int n) => new() { Text = s, FontSize = n, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0,6,0,6) };
    static TextBox Box(string s) => new() { Text = s, Padding = new Thickness(8), FlowDirection = FlowDirection.LeftToRight, MaxLength = 255 };
    void Row(string name, TextBox host, TextBox number)
    {
        var grid = new Grid(); grid.ColumnDefinitions.Add(new()); grid.ColumnDefinitions.Add(new() { Width = new GridLength(82) });
        Grid.SetColumn(number,1); number.Margin = new Thickness(8,0,0,0); host.ToolTip = name; number.ToolTip = "پورت";
        panel.Children.Add(Label(name + " و پورت",14)); grid.Children.Add(host); grid.Children.Add(number); panel.Children.Add(grid);
    }
    public Desk()
    {
        Title = "FlowDesk | میز کار راه دور"; Width = 490; Height = 570; MinWidth = 390; MinHeight = 400; WindowStartupLocation = WindowStartupLocation.CenterScreen;
        FlowDirection = FlowDirection.RightToLeft; FontFamily = new FontFamily("Segoe UI"); FontSize = 15;
        Content = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        panel.Children.Add(Label("میز کار راه دور",30)); panel.Children.Add(Label("ورود با حساب ویندوز در پنجرهٔ جلسه انجام می‌شود.",14));
        Row("نام یا IP سرور",server,port); slow.Margin = new Thickness(0,18,0,0); panel.Children.Add(slow);
        panel.Children.Add(Label("تصویر کوچک‌تر، بدون صدا و جلوه‌های گرافیکی؛ ماوس و کیبورد فعال می‌مانند.",13));
        socks.Margin = new Thickness(0,12,0,0); panel.Children.Add(socks); Row("آدرس پروکسی",proxy,proxyPort);
        void Update() => proxy.IsEnabled = proxyPort.IsEnabled = socks.IsChecked == true;
        socks.Checked += (_,_) => Update(); socks.Unchecked += (_,_) => Update(); Update();
        panel.Children.Add(start); panel.Children.Add(status); start.Click += async (_,_) => await RunSession();
        Theme(); SystemEvents.UserPreferenceChanged += ThemeChanged;
        Closed += (_,_) => { closing = true; SystemEvents.UserPreferenceChanged -= ThemeChanged; try { if (client is { HasExited:false }) client.Kill(true); } catch (InvalidOperationException) {} }; 
    }
    void ThemeChanged(object sender, UserPreferenceChangedEventArgs e) => Dispatcher.InvokeAsync(Theme);
    void Theme()
    {
        bool dark = Equals(Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme",1),0);
        Background = new SolidColorBrush(dark ? Color.FromRgb(24,34,49) : Color.FromRgb(243,247,250)); Foreground = dark ? Brushes.WhiteSmoke : Brushes.MidnightBlue;
        slow.Foreground = socks.Foreground = Foreground;
    }
    static string Endpoint(string raw, string number)
    {
        string h = raw.Trim(); if (h.StartsWith('[') && h.EndsWith(']')) h = h[1..^1];
        if (IPAddress.TryParse(h,out var ip)) h = ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6 ? $"[{ip}]" : ip.ToString();
        else if (Uri.CheckHostName(h) != UriHostNameType.Dns || h.Any(c => !(char.IsAsciiLetterOrDigit(c) || c is '-' or '.'))) throw new FormatException("نام میزبان یا IP معتبر وارد کن؛ آدرس نباید شامل پروتکل یا پورت باشد.");
        if (!int.TryParse(number.Trim(),NumberStyles.None,CultureInfo.InvariantCulture,out int p) || p is <1 or >65535) throw new FormatException("پورت باید عدد انگلیسی بین ۱ تا ۶۵۵۳۵ باشد."); return $"{h}:{p}";
    }
    static string Engine()
    {
        Directory.CreateDirectory(Root); using var data = Assembly.GetExecutingAssembly().GetManifestResourceStream("engine") ?? throw new IOException("Missing engine resource");
        string dir = Path.Combine(Root, Convert.ToHexString(SHA256.HashData(data))), exe = Path.Combine(dir,"sdl-freerdp.exe"); if (File.Exists(exe)) return exe;
        data.Position = 0; string tmp = Path.Combine(Root,Guid.NewGuid().ToString("N")); Directory.CreateDirectory(tmp);
        try { ZipFile.ExtractToDirectory(data,tmp); if (!File.Exists(Path.Combine(tmp,"sdl-freerdp.exe"))) throw new IOException("Incomplete engine"); try { Directory.Move(tmp,dir); } catch(IOException) when(File.Exists(exe)) {} }
        finally { if(Directory.Exists(tmp)) Directory.Delete(tmp,true); } return exe;
    }
    async Task RunSession()
    {
        if (!start.IsEnabled) return; start.IsEnabled = false;
        try {
            string dest = Endpoint(server.Text,port.Text); string? via = socks.IsChecked == true ? Endpoint(proxy.Text,proxyPort.Text) : null; bool lite = slow.IsChecked == true;
            status.Text = "در حال آماده‌سازی موتور اتصال…"; panel.IsEnabled = false; string exe = await Task.Run(Engine); if (closing) return;
            var psi = new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Root };
            foreach(string key in psi.Environment.Keys.Where(k => k.EndsWith("_proxy",StringComparison.OrdinalIgnoreCase)).ToArray()) psi.Environment.Remove(key);
            foreach(string key in new[]{"APPDATA","LOCALAPPDATA","HOME","XDG_CONFIG_HOME","XDG_CACHE_HOME"}) psi.Environment[key] = Root;
            void Add(params string[] args) { foreach(var a in args) psi.ArgumentList.Add(a); }
            Add("/v:"+dest,"/sec:nla","+auto-reconnect","/auto-reconnect-max-retries:12","/title:FlowDesk - "+dest);
            if (via != null) Add("/proxy:socks5://"+via,"-multitransport");
            //DEFAULT: Favor static administration screens, not video playback.
            if (lite) Add("/network:modem","/size:800x600","/bpp:16","/audio-mode:2","-clipboard","-fonts","-themes","-wallpaper","-window-drag","-menu-anims","+compression","/compression-level:2","/timeout:45000");
            else Add("/network:auto","/size:1280x720","+clipboard");
            using var proc = Process.Start(psi) ?? throw new IOException("Engine did not start"); client = proc;
            status.Text = via == null ? $"پنجرهٔ جلسه باز شد؛ مسیر مستقیم به {dest}" : $"پنجرهٔ جلسه باز شد؛ مسیر {via} به {dest}";
            await proc.WaitForExitAsync(); client = null; status.Text = proc.ExitCode is 0 or 1 ? "پنجرهٔ جلسه بسته شد." : $"جلسه پایان یافت (کد {proc.ExitCode}). آدرس، مسیر شبکه و دسترسی حساب را بررسی کن.";
        } catch (FormatException e) { status.Text = e.Message; } catch(Exception e) { status.Text = "اجرای جلسه ممکن نشد: " + e.Message; }
        finally { client = null; panel.IsEnabled = true; start.IsEnabled = true; }
    }
}
