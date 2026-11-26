using System.Speech.Synthesis;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using Microsoft.Win32;

namespace Ripetitore;

public partial class MainWindow : Window
{
    private const int MaxCount = 100_000;
    private SpeechSynthesizer? _synth;
    private CancellationTokenSource? _speakCts;
    private readonly Scene3D _scene;
    private DateTime _start = DateTime.Now;
    private Point _mouse, _lastTrail;
    private bool _demo;
    private bool _scaring;
    private readonly CityEffect? _city;
    private double _cityZ, _anger, _fpsAcc, _glitchT = 2;
    private int _fpsFrames;
    private readonly SimpleShader? _lens, _glitchFx;
    private double _glitchAmt, _lightningT = 4, _flashAge = 99, _flash;

    private sealed class Particle
    {
        public required Shape Shape;
        public double X, Y, Vx, Vy, Life, MaxLife, Spin, Angle, Gravity = 420, Drag = 1.2;
    }
    private readonly List<Particle> _particles = new();

    public MainWindow()
    {
        InitializeComponent();
        _scene = new Scene3D(Scene);
        _scene.SetText(InputText.Text);
        var cl = Environment.GetCommandLineArgs();
        _city = cl.Contains("--nocity") ? null : CityEffect.TryCreate();
        if (cl.Contains("--no3d")) Scene.Visibility = Visibility.Collapsed;
        if (_city != null) City.Effect = _city;
        else Fps.Text = "RT OFF";
        if (!cl.Contains("--nopost"))
        {
            _lens = SimpleShader.TryCreate(PostShaders.Lens, "lens");
            _glitchFx = SimpleShader.TryCreate(PostShaders.Glitch, "glitch");
            if (_lens != null) World.Effect = _lens;
            if (_glitchFx != null) Root.Effect = _glitchFx;
        }
        Loaded += (_, _) => { Intro(); Generate(); };
        Loaded += SelfShotIfRequested;
        Loaded += DemoIfRequested;
        CompositionTarget.Rendering += OnFrame;
    }

    // Uso interno: Ripetitore.exe --demo  -> sequenza automatica per registrare il trailer (~40 s), poi chiude
    private async void DemoIfRequested(object? s, RoutedEventArgs e)
    {
        if (!Environment.GetCommandLineArgs().Contains("--demo")) return;
        Topmost = true;
        _demo = true;
        Title = "RipetitoreDemo";
        var center = new Point(ActualWidth / 2, ActualHeight / 2);
        async Task MoveMouse(Point to, int ms)
        {
            var from = _mouse;
            for (int k = 1; k <= ms / 16; k++)
            {
                var t = k * 16.0 / ms; t = t * t * (3 - 2 * t);
                var p = new Point(from.X + (to.X - from.X) * t, from.Y + (to.Y - from.Y) * t);
                if ((p - _lastTrail).Length > 6) { Trail(p); _lastTrail = p; }
                _mouse = p;
                _scene.Look(p.X / Root.ActualWidth * 2 - 1, p.Y / Root.ActualHeight * 2 - 1);
                await Task.Delay(16);
            }
        }
        async Task Type(string text)
        {
            InputText.Text = "";
            InputText.Focus();
            foreach (var ch in text)
            {
                InputText.Text += ch;
                InputText.CaretIndex = InputText.Text.Length;
                await Task.Delay(110);
            }
        }

        _mouse = center;
        await Task.Delay(2500);                                     // intro: camera che arriva
        await MoveMouse(InputText.TranslatePoint(new Point(120, 20), Root), 900);
        await Type("Ciao mondo!");
        await Task.Delay(400);
        CountText.Text = "10000";
        await MoveMouse(GenerateBtn.TranslatePoint(new Point(170, 27), Root), 900);
        await Task.Delay(300);
        Generate();
        await Task.Delay(3500);
        await MoveMouse(new Point(ActualWidth - 80, ActualHeight - 160), 1400);
        await MoveMouse(new Point(200, 300), 1600);
        await MoveMouse(ViewBtn.TranslatePoint(new Point(40, 14), Root), 900);
        SetCityView(true);                                          // vista città in ray tracing
        await MoveMouse(new Point(ActualWidth * 0.3, ActualHeight * 0.6), 2500);
        await MoveMouse(new Point(ActualWidth * 0.75, ActualHeight * 0.35), 3000);
        _scene.Burst(); _glitchAmt = 0.6;
        await MoveMouse(new Point(ActualWidth * 0.5, ActualHeight * 0.5), 2500);
        _lightningT = 0;                                            // fulmine
        await Task.Delay(2500);
        SetCityView(false);
        await Task.Delay(1200);
        await MoveMouse(GenerateBtn.TranslatePoint(new Point(170, 27), Root), 900);
        Jumpscare();                                                // jumpscare (senza mostrare insulti)
        for (int k = 0; k < 40; k++) { await MoveMouse(new Point(center.X + Math.Sin(k) * 260, center.Y + Math.Cos(k * 1.3) * 160), 90); }
        Scare_Dismiss(this, null!);
        await Task.Delay(1500);
        InputText.Text = "Fatto a mano. Senza AI.";
        Generate();
        await Task.Delay(3000);
        Close();
    }

    // Uso interno: Ripetitore.exe --shot file.png [testo]  -> salva uno screenshot e chiude
    private async void SelfShotIfRequested(object? s, RoutedEventArgs e)
    {
        var args = Environment.GetCommandLineArgs();
        var i = Array.IndexOf(args, "--shot");
        if (i < 0 || i + 1 >= args.Length) return;
        Topmost = true;
        if (args.Contains("--view")) SetCityView(true);
        await Task.Delay(1200);
        if (i + 2 < args.Length) { InputText.Text = args[i + 2]; Generate(); }
        await Task.Delay(2600);
        System.IO.File.WriteAllText(args[i + 1] + ".txt", Fps.Text);
        ScreenGrab.Save(this, args[i + 1]);
        Close();
    }

    // ================= Finestra =================

    private void Root_SizeChanged(object sender, SizeChangedEventArgs e) =>
        Root.Clip = new RectangleGeometry(new Rect(e.NewSize));

    private void Window_MouseMove(object sender, MouseEventArgs e)
    {
        if (_demo) return;
        var np = e.GetPosition(Root);
        if ((np - _lastTrail).Length > 6) { Trail(np); _lastTrail = np; }
        _mouse = np;
        _scene.Look(_mouse.X / Root.ActualWidth * 2 - 1, _mouse.Y / Root.ActualHeight * 2 - 1);
    }

    private void TitleBar_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2) ToggleMax();
        else DragMove();
    }
    // Sponsor: PayPal, Patreon, Ko-fi ed Equity portano tutti al canale di Favij
    private const string SponsorUrl = "https://www.youtube.com/@FavijTV";
    private void Sponsor_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement fe)
        {
            var at = fe.TranslatePoint(new Point(fe.ActualWidth / 2, fe.ActualHeight / 2), Root);
            Explode(at, 50, new[] { Color.FromRgb(0x00, 0xC8, 0x53), Color.FromRgb(0xFC, 0xEE, 0x0A), Colors.White });
        }
        ShowToast("Grazie per il supporto, choom 💸");
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(SponsorUrl) { UseShellExecute = true }); } catch { }
    }

    // Vista città: nasconde l'interfaccia e mostra il ray tracing a tutto schermo
    private bool _cityView;
    private void View_Click(object sender, RoutedEventArgs e) => SetCityView(!_cityView);
    private void SetCityView(bool on)
    {
        _cityView = on;
        var d = TimeSpan.FromMilliseconds(450);
        foreach (UIElement el in new UIElement[] { MainUi, Vignette })
        {
            el.BeginAnimation(OpacityProperty, new DoubleAnimation(on ? 0 : 1, d));
            el.IsHitTestVisible = el == MainUi && !on;
        }
        ViewBtn.Content = on ? "◈  TORNA ALL'APP" : "◈  VISTA CITTÀ";
    }

    private void Min_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void Max_Click(object sender, RoutedEventArgs e) => ToggleMax();
    private void Close_Click(object sender, RoutedEventArgs e) => Close();
    private void ToggleMax() =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    // ================= Intro =================

    private void Intro()
    {
        // I controlli a sinistra entrano uno dopo l'altro
        int k = 0;
        foreach (UIElement child in LeftPanel.Children)
        {
            var tt = new TranslateTransform(-40, 0);
            child.RenderTransform = tt;
            child.Opacity = 0;
            var delay = TimeSpan.FromMilliseconds(350 + k++ * 70);
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            tt.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(-40, 0, TimeSpan.FromMilliseconds(600)) { BeginTime = delay, EasingFunction = ease });
            child.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(500)) { BeginTime = delay });
        }

        // La card dei risultati "atterra"
        ResultCard.Opacity = 0;
        ResultCard.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(700)) { BeginTime = TimeSpan.FromMilliseconds(700) });
        var pop = new DoubleAnimation(0.85, 1, TimeSpan.FromMilliseconds(900))
        { BeginTime = TimeSpan.FromMilliseconds(700), EasingFunction = new ElasticEase { Oscillations = 1, Springiness = 6 } };
        CardScale.BeginAnimation(ScaleTransform.ScaleXProperty, pop);
        CardScale.BeginAnimation(ScaleTransform.ScaleYProperty, pop);
    }

    // ================= Loop per frame (effetti 2D) =================

    private DateTime _lastFrame = DateTime.Now;

    private void OnFrame(object? sender, EventArgs e)
    {
        var now = DateTime.Now;
        var dt = Math.Min(0.05, (now - _lastFrame).TotalSeconds);
        _lastFrame = now;
        var t = (now - _start).TotalSeconds;

        UpdateCyber(t, dt);

        // Faretto morbido sul mouse
        var sx = Canvas.GetLeft(Spot); if (double.IsNaN(sx)) sx = 0;
        var sy = Canvas.GetTop(Spot); if (double.IsNaN(sy)) sy = 0;
        Canvas.SetLeft(Spot, sx + (_mouse.X - 260 - sx) * Math.Min(1, dt * 8));
        Canvas.SetTop(Spot, sy + (_mouse.Y - 260 - sy) * Math.Min(1, dt * 8));

        // Logo che gira, titolo con aberrazione cromatica che respira
        LogoSpin.Angle = t * 60 % 360;
        var ab = 1.2 + Math.Sin(t * 1.7) * 0.8;
        TitleR.X = ab; TitleR.Y = -ab * 0.3;
        TitleC.X = -ab; TitleC.Y = ab * 0.3;
        if (Random.Shared.NextDouble() < 0.012) { TitleR.X += 6; TitleC.X -= 6; } // micro-glitch casuale

        // Bordo della card che "scorre"
        CardBorder.StartPoint = new Point(0.5 + Math.Cos(t * 0.8) * 0.5, 0.5 + Math.Sin(t * 0.8) * 0.5);
        CardBorder.EndPoint = new Point(0.5 - Math.Cos(t * 0.8) * 0.5, 0.5 - Math.Sin(t * 0.8) * 0.5);

        // Tilt della card verso il mouse (finto 3D)
        if (Root.ActualWidth > 0)
        {
            var nx = _mouse.X / Root.ActualWidth * 2 - 1;
            var ny = _mouse.Y / Root.ActualHeight * 2 - 1;
            CardSkew.AngleY += (-nx * 0.7 - CardSkew.AngleY) * Math.Min(1, dt * 5);
            CardSkew.AngleX += (ny * 0.5 - CardSkew.AngleX) * Math.Min(1, dt * 5);
        }

        // Glow del numero
        CountGlow.BlurRadius = 26 + Math.Sin(t * 2.2) * 10;

        // Jumpscare: occhi che seguono il mouse + glitch
        if (_scaring)
        {
            var c = new Point(Root.ActualWidth / 2, Root.ActualHeight / 2 - 80);
            var v = _mouse - c;
            if (v.Length > 0.1) v.Normalize();
            PupilL.X = PupilR.X = v.X * 13;
            PupilL.Y = PupilR.Y = v.Y * 9;

            GlitchR.X = 4 + (Random.Shared.NextDouble() - 0.5) * 14;
            GlitchR.Y = (Random.Shared.NextDouble() - 0.5) * 6;
            GlitchC.X = -4 + (Random.Shared.NextDouble() - 0.5) * 14;
            GlitchC.Y = (Random.Shared.NextDouble() - 0.5) * 6;
            var s = 1 + Math.Pow(Math.Max(0, Math.Sin(t * 9)), 8) * 0.06;
            ScareScale.ScaleX = ScareScale.ScaleY = s;
        }

        // Particelle
        for (int i = _particles.Count - 1; i >= 0; i--)
        {
            var p = _particles[i];
            p.Life += dt;
            if (p.Life >= p.MaxLife) { Particles.Children.Remove(p.Shape); _particles.RemoveAt(i); continue; }
            p.Vy += p.Gravity * dt;
            p.Vx *= Math.Exp(-dt * p.Drag);
            p.Vy *= p.Gravity == 0 ? Math.Exp(-dt * p.Drag) : 1;
            p.X += p.Vx * dt; p.Y += p.Vy * dt;
            p.Angle += p.Spin * dt;
            Canvas.SetLeft(p.Shape, p.X); Canvas.SetTop(p.Shape, p.Y);
            ((RotateTransform)p.Shape.RenderTransform).Angle = p.Angle;
            p.Shape.Opacity = 1 - p.Life / p.MaxLife;
        }
    }

    private void UpdateCyber(double t, double dt)
    {
        // Città in ray marching: tempo, rabbia, mouse, avanzamento camera
        _anger += ((_scene.Angry ? 1 : 0) - _anger) * Math.Min(1, dt * 6);
        _cityZ += dt * 3.2 * Math.Min(_scene.Boost, 6);
        if (_city != null && Root.ActualWidth > 0)
        {
            var nx = _mouse.X / Root.ActualWidth * 2 - 1;
            var ny = _mouse.Y / Root.ActualHeight * 2 - 1;
            _city.Params = new System.Windows.Media.Media3D.Point4D(t, _anger, nx, ny);
            _city.Size = new System.Windows.Media.Media3D.Point4D(City.ActualWidth, City.ActualHeight, _cityZ, _flash);
        }

        // Fulmini: doppio lampo ogni tanto
        _lightningT -= dt;
        if (_lightningT <= 0) { _lightningT = 6 + Random.Shared.NextDouble() * 12; _flashAge = 0; }
        _flashAge += dt;
        _flash = _flashAge < 0.07 ? 1 : _flashAge < 0.15 ? 0.15 : _flashAge < 0.25 ? 0.85 : 0.85 * Math.Exp(-(_flashAge - 0.25) * 7);

        // Post-processing e glitch
        _glitchAmt *= Math.Exp(-dt * 3.5);
        if (_scaring) _glitchAmt = Math.Max(_glitchAmt, 0.2 + (Random.Shared.NextDouble() < 0.1 ? 0.8 : 0));
        if (_lens != null)
        {
            _lens.A = new System.Windows.Media.Media3D.Point4D(t, _anger * 0.6 + (_scene.Boost - 1) * 0.04, _flash, (Math.Sin(t * 16) > 0 ? 1 : -1) * _scene.PoliceNear * 0.8);
            _lens.B = new System.Windows.Media.Media3D.Point4D(Math.Max(1, World.ActualWidth), Math.Max(1, World.ActualHeight), Math.Max(0, (_scene.Boost - 1.3) / 8), 0);
        }
        if (_glitchFx != null)
        {
            _glitchFx.A = new System.Windows.Media.Media3D.Point4D(t, _glitchAmt, 0, 0);
            _glitchFx.B = new System.Windows.Media.Media3D.Point4D(Math.Max(1, Root.ActualWidth), Math.Max(1, Root.ActualHeight), 0, 0);
        }

        // FPS
        _fpsAcc += dt; _fpsFrames++;
        if (_fpsAcc >= 0.5)
        {
            if (_city != null) Fps.Text = $"RT ON // {_fpsFrames / _fpsAcc:0} FPS";
            _fpsAcc = 0; _fpsFrames = 0;
        }

        // Linea di scansione, ticker, orologio, telemetria
        var h = Root.ActualHeight;
        ScanMove.Y = (t * 140) % (h + 240) - 120;
        TickerMove.X = Root.ActualWidth - (t * 70) % (Root.ActualWidth + Ticker.ActualWidth);
        Clock.Text = DateTime.Now.ToString("HH:mm:ss") + " // NC-" + (2077 + (int)(t / 60));
        if ((int)(t * 10) % 3 == 0)
            Telemetry.Text = $"CPU  {35 + Math.Sin(t) * 20 + Random.Shared.Next(5):00}%\n" +
                             $"NET  {Random.Shared.Next(100, 999)} Mb/s\n" +
                             $"SYNC {(Math.Sin(t * 0.7) * 0.5 + 0.5) * 100:00.0}%\n" +
                             $"0x{Random.Shared.Next(0x10000, 0xFFFFF):X5}";

        // Glitch casuale: una striscia colorata e il titolo che salta
        _glitchT -= dt;
        if (_glitchT <= 0)
        {
            _glitchT = 1.2 + Random.Shared.NextDouble() * 3.5;
            GlitchSliceMove.Y = Random.Shared.NextDouble() * h;
            GlitchSlice.Height = 4 + Random.Shared.NextDouble() * 22;
            var a = new DoubleAnimationUsingKeyFrames();
            a.KeyFrames.Add(new DiscreteDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.Zero)));
            a.KeyFrames.Add(new DiscreteDoubleKeyFrame(0.3, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(50))));
            a.KeyFrames.Add(new DiscreteDoubleKeyFrame(0.9, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(90))));
            a.KeyFrames.Add(new DiscreteDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(140))));
            GlitchSlice.BeginAnimation(OpacityProperty, a);
            TitleR.X += 10; TitleC.X -= 10;
            _glitchAmt = Math.Max(_glitchAmt, 0.3 + Random.Shared.NextDouble() * 0.4);
        }
    }

    // Scia al neon dietro al cursore
    private static readonly Color[] TrailColors = { Color.FromRgb(0xFC, 0xEE, 0x0A), Color.FromRgb(0x00, 0xF0, 0xFF), Color.FromRgb(0xFF, 0x00, 0x3C) };
    private int _trailIx;
    private void Trail(Point at)
    {
        if (_particles.Count > 600) return;
        var col = TrailColors[(_trailIx++ / 6) % TrailColors.Length];
        var size = 5 + Random.Shared.NextDouble() * 4;
        var s = new Ellipse
        {
            Width = size, Height = size, Fill = new SolidColorBrush(col),
            RenderTransform = new RotateTransform(), RenderTransformOrigin = new Point(0.5, 0.5),
            Effect = _trailIx % 3 == 0 ? new DropShadowEffect { Color = col, BlurRadius = 10, ShadowDepth = 0 } : null,
        };
        Particles.Children.Add(s);
        _particles.Add(new Particle
        {
            Shape = s, X = at.X - size / 2, Y = at.Y - size / 2,
            Vx = (Random.Shared.NextDouble() - 0.5) * 40, Vy = (Random.Shared.NextDouble() - 0.5) * 40,
            MaxLife = 0.45 + Random.Shared.NextDouble() * 0.3, Gravity = 0, Drag = 3,
        });
    }

    // Scintille dal campo di testo mentre scrivi
    private void TypeSparks()
    {
        if (!IsLoaded || !InputText.IsVisible) return;
        var r = InputText.GetRectFromCharacterIndex(Math.Max(0, InputText.CaretIndex));
        var at = InputText.TranslatePoint(new Point(r.X, r.Y + r.Height / 2), Root);
        for (int i = 0; i < 10; i++)
        {
            var size = 2 + Random.Shared.NextDouble() * 4;
            var col = TrailColors[Random.Shared.Next(TrailColors.Length)];
            var s = new Rectangle { Width = size * 2, Height = size * 0.6, Fill = new SolidColorBrush(col), RenderTransform = new RotateTransform(), RenderTransformOrigin = new Point(0.5, 0.5) };
            Particles.Children.Add(s);
            var a = -Math.PI / 2 + (Random.Shared.NextDouble() - 0.5) * 2.4;
            var v = 120 + Random.Shared.NextDouble() * 260;
            _particles.Add(new Particle
            {
                Shape = s, X = at.X, Y = at.Y, Vx = Math.Cos(a) * v, Vy = Math.Sin(a) * v,
                MaxLife = 0.4 + Random.Shared.NextDouble() * 0.4, Spin = (Random.Shared.NextDouble() - 0.5) * 1200, Gravity = 900,
            });
        }
    }

    private void Explode(Point at, int count, Color[] palette)
    {
        for (int i = 0; i < count; i++)
        {
            var size = 4 + Random.Shared.NextDouble() * 8;
            Shape s = Random.Shared.Next(3) switch
            {
                0 => new Ellipse { Width = size, Height = size },
                1 => new Rectangle { Width = size, Height = size * 0.5, RadiusX = 1, RadiusY = 1 },
                _ => new Polygon { Points = new PointCollection { new(0, size), new(size / 2, 0), new(size, size) } },
            };
            var col = palette[Random.Shared.Next(palette.Length)];
            s.Fill = new SolidColorBrush(col);
            s.RenderTransform = new RotateTransform();
            s.RenderTransformOrigin = new Point(0.5, 0.5);
            s.Effect = i % 4 == 0 ? new DropShadowEffect { Color = col, BlurRadius = 12, ShadowDepth = 0 } : null;
            var a = Random.Shared.NextDouble() * Math.PI * 2;
            var v = 200 + Random.Shared.NextDouble() * 550;
            var p = new Particle
            {
                Shape = s, X = at.X, Y = at.Y, Vx = Math.Cos(a) * v, Vy = Math.Sin(a) * v - 250,
                MaxLife = 0.9 + Random.Shared.NextDouble() * 0.9, Spin = (Random.Shared.NextDouble() - 0.5) * 900,
            };
            Particles.Children.Add(s);
            _particles.Add(p);
        }
    }

    // ================= Input =================

    private void Count_PreviewTextInput(object sender, TextCompositionEventArgs e) =>
        e.Handled = !e.Text.All(char.IsDigit);

    private void Preset_Checked(object sender, RoutedEventArgs e)
    {
        if (CountText != null && sender is RadioButton rb) CountText.Text = rb.Content?.ToString();
        _scene?.Pulse();
    }

    private void Any_Changed(object sender, RoutedEventArgs e)
    {
        if (GenerateBtn != null) GenerateBtn.Content = "GENERA  ▶";
    }

    private void Input_Changed(object sender, TextChangedEventArgs e)
    {
        Any_Changed(sender, e);
        if (_scene == null) return;
        _scene.Pulse();
        TypeSparks();
        // I cartelli 3D mostrano il testo mentre scrivi, ma mai un insulto
        _scene.SetText(SlurFilter.Contains(InputText.Text) ? "???" : InputText.Text);
    }

    private int ReadCount()
    {
        if (!int.TryParse(CountText.Text, out var n) || n < 1) n = 1;
        if (n > MaxCount)
        {
            n = MaxCount;
            CountText.Text = n.ToString();
            ShowToast($"Massimo {MaxCount:N0}");
        }
        return n;
    }

    private string Separator =>
        SepSpace.IsChecked == true ? " " : SepComma.IsChecked == true ? ", " : Environment.NewLine;

    // ================= Genera =================

    private void Generate_Click(object sender, RoutedEventArgs e) => Generate();

    private void Generate()
    {
        var text = InputText.Text;
        if (string.IsNullOrWhiteSpace(text)) { ShowToast("Scrivi prima un testo"); return; }
        if (SlurFilter.Contains(text)) { Jumpscare(); return; }

        var n = ReadCount();
        var sep = Separator;
        var numbered = Numbered.IsChecked == true;

        var sb = new StringBuilder((text.Length + sep.Length + 8) * n);
        for (int i = 1; i <= n; i++)
        {
            if (numbered) sb.Append(i).Append(". ");
            sb.Append(text);
            if (i < n) sb.Append(sep);
        }
        Output.Text = sb.ToString();
        Output.ScrollToHome();

        Stats.Text = $"RIPETIZIONI // {Output.Text.Length:N0} CARATTERI // {Encoding.UTF8.GetByteCount(Output.Text) / 1024.0:0.0} KB";
        AnimateCount(n);
        _scene.SetText(text);
        _scene.Burst();
        _glitchAmt = Math.Max(_glitchAmt, 0.55);
        GenerateBtn.Content = "RIGENERA  ↻";

        if (IsLoaded && GenerateBtn.IsVisible)
        {
            var at = GenerateBtn.TranslatePoint(new Point(GenerateBtn.ActualWidth / 2, GenerateBtn.ActualHeight / 2), Root);
            Explode(at, 70, new[] { Color.FromRgb(0xFC, 0xEE, 0x0A), Color.FromRgb(0x00, 0xF0, 0xFF), Color.FromRgb(0xFF, 0x00, 0x3C), Colors.White });
        }

        // Il pannello risultati "rimbalza"
        var bounce = new DoubleAnimation(1.035, 1, TimeSpan.FromMilliseconds(600)) { EasingFunction = new ElasticEase { Oscillations = 2, Springiness = 5 } };
        CardScale.BeginAnimation(ScaleTransform.ScaleXProperty, bounce);
        CardScale.BeginAnimation(ScaleTransform.ScaleYProperty, bounce);
    }

    private void AnimateCount(int target)
    {
        var start = DateTime.Now;
        var duration = TimeSpan.FromMilliseconds(900);
        EventHandler? tick = null;
        tick = (_, _) =>
        {
            var t = Math.Min(1, (DateTime.Now - start) / duration);
            var eased = 1 - Math.Pow(1 - t, 4);
            BigCount.Text = ((int)(target * eased)).ToString("N0");
            if (t >= 1) CompositionTarget.Rendering -= tick;
        };
        CompositionTarget.Rendering += tick;
    }

    // ================= Azioni =================

    private void Copy_Click(object sender, RoutedEventArgs e)
    {
        if (Output.Text.Length == 0) return;
        Clipboard.SetText(Output.Text);
        ShowToast("Copiato negli appunti ✓");
        _scene.Pulse();
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (Output.Text.Length == 0) return;
        var dlg = new SaveFileDialog { Filter = "Testo (*.txt)|*.txt", FileName = "ripetizioni.txt" };
        if (dlg.ShowDialog(this) == true)
        {
            System.IO.File.WriteAllText(dlg.FileName, Output.Text, Encoding.UTF8);
            ShowToast("Salvato ✓");
        }
    }

    private async void Speak_Click(object sender, RoutedEventArgs e)
    {
        if (_speakCts != null) { StopSpeaking(); return; }

        var text = InputText.Text;
        if (string.IsNullOrWhiteSpace(text)) { ShowToast("Scrivi prima un testo"); return; }
        if (SlurFilter.Contains(text)) { Jumpscare(); return; }
        var n = ReadCount();

        _synth ??= new SpeechSynthesizer();
        var it = _synth.GetInstalledVoices().FirstOrDefault(v => v.Enabled && v.VoiceInfo.Culture.TwoLetterISOLanguageName == "it");
        if (it != null) _synth.SelectVoice(it.VoiceInfo.Name);

        _speakCts = new CancellationTokenSource();
        var token = _speakCts.Token;
        SpeakBtn.Content = "■  FERMA";
        SpeakProgress.Visibility = Visibility.Visible;
        SpeakProgress.Maximum = n;
        SpeakProgress.Value = 0;

        try
        {
            for (int i = 1; i <= n && !token.IsCancellationRequested; i++)
            {
                var tcs = new TaskCompletionSource();
                EventHandler<SpeakCompletedEventArgs> done = (_, _) => tcs.TrySetResult();
                _synth.SpeakCompleted += done;
                _synth.SpeakAsync(text);
                _scene.Pulse();
                using (token.Register(() => { _synth.SpeakAsyncCancelAll(); tcs.TrySetResult(); }))
                    await tcs.Task;
                _synth.SpeakCompleted -= done;

                SpeakProgress.Value = i;
                BigCount.Text = $"{i:N0} / {n:N0}";
            }
        }
        finally
        {
            _speakCts?.Dispose();
            _speakCts = null;
            SpeakBtn.Content = "◉  LEGGI AD ALTA VOCE";
            SpeakProgress.Visibility = Visibility.Collapsed;
        }
    }

    private void StopSpeaking()
    {
        _speakCts?.Cancel();
        ShowToast("Lettura fermata");
    }

    protected override void OnClosed(EventArgs e)
    {
        _speakCts?.Cancel();
        _synth?.Dispose();
        _scene.Dispose();
        CompositionTarget.Rendering -= OnFrame;
        base.OnClosed(e);
    }

    // ================= Jumpscare =================

    private static readonly string[] AngryLines =
    {
        "Qui gli insulti razzisti non passano.",
        "Seriamente? Riprova con un testo decente.",
        "No. Nemmeno una volta, figuriamoci diecimila.",
        "L'app si rifiuta. Scrivi altro.",
    };

    private void Jumpscare()
    {
        _speakCts?.Cancel();
        Output.Text = "";
        BigCount.Text = "0";
        InputText.Text = "";
        ScareMsg.Text = AngryLines[Random.Shared.Next(AngryLines.Length)];
        _scaring = true;

        System.Media.SystemSounds.Hand.Play();
        _scene.SetAngry(true);
        _glitchAmt = 1;
        Scare.Visibility = Visibility.Visible;
        Scare.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(40)));

        // Flash stroboscopico
        var strobe = new DoubleAnimationUsingKeyFrames();
        double[] seq = { 0.9, 0, 0.7, 0, 0.5, 0, 0.25, 0 };
        for (int i = 0; i < seq.Length; i++)
            strobe.KeyFrames.Add(new DiscreteDoubleKeyFrame(seq[i], KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(55 * i))));
        Strobe.BeginAnimation(OpacityProperty, strobe);

        // Zoom violento in faccia
        var pop = new DoubleAnimation(3.2, 1, TimeSpan.FromMilliseconds(450)) { EasingFunction = new ElasticEase { Oscillations = 2, Springiness = 3 } };
        ScareScale.BeginAnimation(ScaleTransform.ScaleXProperty, pop);
        ScareScale.BeginAnimation(ScaleTransform.ScaleYProperty, pop);
        var clear = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(460) };
        clear.Tick += (_, _) =>
        {
            clear.Stop();
            ScareScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            ScareScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        };
        clear.Start();

        // Terremoto di tutta la finestra
        var shake = new DoubleAnimationUsingKeyFrames();
        double[] xs = { -34, 30, -26, 22, -16, 12, -8, 4, 0 };
        for (int i = 0; i < xs.Length; i++)
            shake.KeyFrames.Add(new LinearDoubleKeyFrame(xs[i], KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(60 * (i + 1)))));
        RootShake.BeginAnimation(TranslateTransform.XProperty, shake);

        // Esplosione di schegge rosse
        Explode(new Point(Root.ActualWidth / 2, Root.ActualHeight / 2 - 60), 120,
            new[] { Color.FromRgb(0xFF, 0x20, 0x20), Color.FromRgb(0xFF, 0x80, 0x20), Colors.White, Color.FromRgb(0x60, 0, 0) });
    }

    private void Scare_Dismiss(object sender, MouseButtonEventArgs e)
    {
        var fade = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(250));
        fade.Completed += (_, _) => { Scare.Visibility = Visibility.Collapsed; _scaring = false; };
        Scare.BeginAnimation(OpacityProperty, fade);
        _scene.SetAngry(false);
        InputText.Focus();
    }

    // ================= Toast =================

    private void ShowToast(string msg)
    {
        ToastText.Text = msg;
        var a = new DoubleAnimationUsingKeyFrames();
        a.KeyFrames.Add(new EasingDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(180))));
        a.KeyFrames.Add(new EasingDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(1600))));
        a.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(1900))));
        Toast.BeginAnimation(OpacityProperty, a);
    }
}
