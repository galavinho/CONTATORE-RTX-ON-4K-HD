using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Media3D;

namespace Ripetitore;

/// <summary>
/// Scena 3D di sfondo:
///  - nucleo "giroscopio" con anelli concentrici, satelliti in orbita e battito
///  - spirale di cartelli 3D che mostrano il testo dell'utente
///  - pavimento a griglia stile synthwave che scorre verso la camera
///  - campo di stelle, detriti fluttuanti, onda d'urto ad ogni "Genera"
///  - camera con intro cinematografica, parallasse sul mouse, modalità rabbia rossa
/// </summary>
public sealed partial class Scene3D
{
    private static readonly Color Violet = Color.FromRgb(0xFF, 0x00, 0x5A);
    private static readonly Color Cyan = Color.FromRgb(0x00, 0xF0, 0xFF);
    private static readonly Color Pink = Color.FromRgb(0xFC, 0xEE, 0x0A);
    private static readonly Color Red = Color.FromRgb(0xFF, 0x18, 0x18);
    private static readonly Color Orange = Color.FromRgb(0xFF, 0x70, 0x10);

    private sealed class Spinner
    {
        public required AxisAngleRotation3D Rot;
        public required TranslateTransform3D Move;
        public double Speed, Phase, BobAmp;
        public Point3D Home;
    }

    private readonly Viewport3D _vp;
    private readonly PerspectiveCamera _cam;
    private readonly PointLight _lightA, _lightB, _coreLight;
    private readonly List<(SolidColorBrush brush, Color normal)> _tintable = new();
    private readonly List<Spinner> _debris = new();

    // Nucleo
    private readonly Point3D _corePos = new(5.6, 0.6, -2);
    private readonly ScaleTransform3D _coreScale = new();
    private readonly AxisAngleRotation3D _coreRot = new(new Vector3D(0.3, 1, 0.2), 0);
    private readonly AxisAngleRotation3D[] _ringRots = new AxisAngleRotation3D[4];
    private readonly AxisAngleRotation3D _satRot = new(new Vector3D(0.2, 1, -0.3), 0);
    private readonly AxisAngleRotation3D _holoRot = new(new Vector3D(0.15, 1, 0), 0);
    private readonly AxisAngleRotation3D _dnaRot = new(new Vector3D(0, 1, 0), 0);
    private readonly SolidColorBrush _blink = new(Colors.Red);
    private readonly List<(TranslateTransform3D move, AxisAngleRotation3D bank, double speed, double y, double z, double phase, List<AxisAngleRotation3D> rotors)> _drones = new();
    private readonly AxisAngleRotation3D _knotRot = new(new Vector3D(0.4, 1, 0.3), 0);

    // Spirale di testo
    private readonly AxisAngleRotation3D _helixRot = new(new Vector3D(0, 1, 0), 0);
    private readonly TextBlock _label = new();
    private readonly Border _labelHost;
    private readonly ImageBrush _labelBrush = new() { Stretch = Stretch.Fill };

    // Griglia, stelle, onda d'urto
    private readonly TranslateTransform3D _gridMove = new();
    private readonly AxisAngleRotation3D _starRot = new(new Vector3D(0.1, 1, 0.05), 0);
    private readonly ScaleTransform3D _waveScale = new(0.01, 0.01, 0.01);
    private readonly SolidColorBrush _waveBrush = new(Color.FromArgb(0, 0x9F, 0x8C, 0xFF));

    private DateTime _last = DateTime.Now;
    private double _t, _boost = 1, _pulse, _wave = 1, _camX, _camY, _tx, _ty, _intro;
    private bool _angry;

    public Scene3D(Viewport3D vp)
    {
        _vp = vp;
        _cam = new PerspectiveCamera(new Point3D(0, 0, 60), new Vector3D(0, 0, -1), new Vector3D(0, 1, 0), 50);
        _vp.Camera = _cam;

        // --- Luci ---
        var lights = new Model3DGroup();
        lights.Children.Add(new AmbientLight(Color.FromRgb(0x1E, 0x1E, 0x2C)));
        lights.Children.Add(new DirectionalLight(Color.FromRgb(0xB0, 0xB0, 0xC8), new Vector3D(-0.6, -0.8, -1)));
        _lightA = new PointLight(Violet, new Point3D(-6, 4, 6)) { Range = 45 };
        _lightB = new PointLight(Cyan, new Point3D(7, -3, 5)) { Range = 45 };
        _coreLight = new PointLight(Pink, _corePos) { Range = 9, QuadraticAttenuation = 0.02 };
        lights.Children.Add(_lightA);
        lights.Children.Add(_lightB);
        lights.Children.Add(_coreLight);
        Add(lights);

        var rnd = new Random(11);

        BuildCore();
        _labelHost = BuildHelix();
        BuildWave();
        BuildDebris(rnd);
        BuildKnot();
        BuildDrones(rnd);
        BuildDna();
        BuildCars(rnd);
        BuildCubeRing(rnd);

        CompositionTarget.Rendering += OnFrame;
    }

    // ================= API =================

    /// <summary>Esplosione: onda d'urto + tutto gira veloce.</summary>
    public void Burst() { _boost = 10; _wave = 0; _pulse = 1; }

    /// <summary>Piccolo battito (es. mentre scrivi).</summary>
    public void Pulse() => _pulse = Math.Max(_pulse, 0.35);

    /// <summary>Testo mostrato sui cartelli della spirale.</summary>
    public void SetText(string text)
    {
        _label.Text = string.IsNullOrWhiteSpace(text) ? "…" : text.Length > 22 ? text[..21] + "…" : text;
        _labelHost.Measure(new Size(512, 128));
        _labelHost.Arrange(new Rect(0, 0, 512, 128));
        _labelHost.UpdateLayout();
        var rtb = new System.Windows.Media.Imaging.RenderTargetBitmap(512, 128, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(_labelHost);
        rtb.Freeze();
        _labelBrush.ImageSource = rtb;
    }

    public void SetAngry(bool angry)
    {
        _angry = angry;
        var d = TimeSpan.FromMilliseconds(angry ? 100 : 700);
        foreach (var (brush, normal) in _tintable)
        {
            var target = angry ? Color.FromArgb(normal.A, Red.R, (byte)(normal.G / 6), (byte)(normal.B / 8)) : normal;
            brush.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(target, d));
        }
        _lightA.Color = angry ? Red : Violet;
        _lightB.Color = angry ? Orange : Cyan;
        _coreLight.Color = angry ? Red : Pink;
        if (angry) { _boost = 25; _wave = 0; }
    }

    public void Look(double nx, double ny) { _tx = nx; _ty = ny; }

    public double Boost => _boost;
    public bool Angry => _angry;

    public void Dispose() => CompositionTarget.Rendering -= OnFrame;

    // ================= Costruzione =================

    private void Add(Model3D m) => _vp.Children.Add(new ModelVisual3D { Content = m });

    private Material Mat(Color c, double glow = 0.33, double spec = 40, bool tint = true)
    {
        var glowBrush = new SolidColorBrush(Color.FromRgb((byte)(c.R * glow), (byte)(c.G * glow), (byte)(c.B * glow)));
        var diffuse = new SolidColorBrush(c);
        if (tint) { _tintable.Add((glowBrush, glowBrush.Color)); _tintable.Add((diffuse, c)); }
        var g = new MaterialGroup();
        g.Children.Add(new DiffuseMaterial(diffuse));
        if (spec > 0) g.Children.Add(new SpecularMaterial(new SolidColorBrush(Colors.White), spec));
        g.Children.Add(new EmissiveMaterial(glowBrush));
        return g;
    }

    private Material Glow(Color c)
    {
        var b = new SolidColorBrush(c);
        _tintable.Add((b, c));
        var g = new MaterialGroup();
        g.Children.Add(new DiffuseMaterial(new SolidColorBrush(Colors.Black)));
        g.Children.Add(new EmissiveMaterial(b));
        return g;
    }

    private void BuildStars(Random rnd)
    {
        var mesh = new MeshGeometry3D();
        for (int i = 0; i < 420; i++)
        {
            // Guscio sferico lontano
            var th = rnd.NextDouble() * Math.PI * 2;
            var ph = Math.Acos(rnd.NextDouble() * 2 - 1);
            var r = 30 + rnd.NextDouble() * 25;
            var c = new Point3D(r * Math.Sin(ph) * Math.Cos(th), r * Math.Cos(ph) * 0.7, -Math.Abs(r * Math.Sin(ph) * Math.Sin(th)) - 5);
            var s = 0.05 + rnd.NextDouble() * 0.12;
            AddQuad(mesh, c, s);
        }
        mesh.Freeze();
        var model = new GeometryModel3D(mesh, Glow(Color.FromRgb(0xC8, 0xD0, 0xFF)));
        model.Transform = new RotateTransform3D(_starRot);
        Add(model);
    }

    private void BuildGrid()
    {
        var mesh = new MeshGeometry3D();
        const double y = -6.5, half = 40, step = 2, depthNear = 12, depthFar = -60;
        for (double x = -half; x <= half; x += step)
            AddBox(mesh, new Point3D(x, y, (depthNear + depthFar) / 2), new Vector3D(0.04, 0.02, depthNear - depthFar));
        for (double z = depthFar; z <= depthNear; z += step)
            AddBox(mesh, new Point3D(0, y, z), new Vector3D(half * 2, 0.02, 0.04));
        mesh.Freeze();

        var grid = new GeometryModel3D(mesh, Glow(Color.FromRgb(0x3A, 0x2C, 0x9A))) { Transform = _gridMove };
        Add(grid);

        // "Sole" synthwave all'orizzonte
        var sun = new MeshGeometry3D();
        AddDisc(sun, new Point3D(-4, -3.5, -58), 9, 64);
        sun.Freeze();
        var sunBrush = new LinearGradientBrush(Color.FromRgb(0xFF, 0x5C, 0xC8), Color.FromRgb(0x7C, 0x5C, 0xFF), 90);
        var sunMat = new MaterialGroup();
        sunMat.Children.Add(new DiffuseMaterial(Brushes.Black));
        sunMat.Children.Add(new EmissiveMaterial(sunBrush));
        Add(new GeometryModel3D(sun, sunMat));
    }

    private void BuildCore()
    {
        var group = new Model3DGroup();

        // Gemma centrale che pulsa
        var core = new GeometryModel3D(SpikyBall(1.05, 2, 0.45), Mat(Violet, 0.5, 80));
        var coreT = new Transform3DGroup();
        coreT.Children.Add(new RotateTransform3D(_coreRot));
        coreT.Children.Add(_coreScale);
        core.Transform = coreT;
        group.Children.Add(core);

        // Guscio interno a ottaedro, ruota al contrario
        var shell = new GeometryModel3D(Octahedron(0.75), Mat(Pink, 0.8, 0));
        shell.Transform = new RotateTransform3D(new AxisAngleRotation3D(new Vector3D(1, 0, 0), 0));
        group.Children.Add(shell);

        // Anelli del giroscopio
        Color[] rc = { Cyan, Violet, Pink, Cyan };
        double[] radii = { 2.0, 2.5, 3.0, 3.6 };
        Vector3D[] axes = { new(1, 0, 0), new(0, 1, 0), new(1, 1, 0), new(0, 1, 1) };
        for (int i = 0; i < 4; i++)
        {
            _ringRots[i] = new AxisAngleRotation3D(axes[i], i * 40);
            var ring = new GeometryModel3D(Torus(radii[i], 0.045 + i * 0.01, 96, 10), Mat(rc[i], 0.9, 60))
            { Transform = new RotateTransform3D(_ringRots[i]) };
            group.Children.Add(ring);
        }

        // Satelliti in orbita
        var sats = new Model3DGroup();
        for (int i = 0; i < 8; i++)
        {
            var a = i * Math.PI * 2 / 8;
            var r = i % 2 == 0 ? 4.4 : 3.3;
            var sat = new GeometryModel3D(i % 2 == 0 ? Octahedron(0.18) : Icosahedron(0.14), Mat(i % 2 == 0 ? Cyan : Pink, 0.9, 0))
            { Transform = new TranslateTransform3D(Math.Cos(a) * r, Math.Sin(a * 2) * 0.6, Math.Sin(a) * r) };
            sats.Children.Add(sat);
        }
        sats.Transform = new RotateTransform3D(_satRot);
        group.Children.Add(sats);

        // Sfera olografica a meridiani e paralleli
        var holo = new Model3DGroup();
        var holoMat = Glow(Color.FromArgb(0x90, 0x00, 0xF0, 0xFF));
        for (int i = 1; i < 7; i++)
        {
            var lat = -Math.PI / 2 + i * Math.PI / 7;
            var rr = 4.9 * Math.Cos(lat);
            holo.Children.Add(new GeometryModel3D(Torus(rr, 0.012, 72, 4), holoMat)
            {
                BackMaterial = holoMat,
                Transform = new Transform3DGroup
                {
                    Children = { new RotateTransform3D(new AxisAngleRotation3D(new Vector3D(1, 0, 0), 90)), new TranslateTransform3D(0, 4.9 * Math.Sin(lat), 0) },
                },
            });
        }
        for (int i = 0; i < 6; i++)
            holo.Children.Add(new GeometryModel3D(Torus(4.9, 0.012, 72, 4), holoMat)
            { BackMaterial = holoMat, Transform = new RotateTransform3D(new AxisAngleRotation3D(new Vector3D(0, 1, 0), i * 30)) });
        holo.Transform = new RotateTransform3D(_holoRot);
        group.Children.Add(holo);

        group.Transform = new TranslateTransform3D(_corePos.X, _corePos.Y, _corePos.Z);
        Add(group);
    }

    private Border BuildHelix()
    {
        _label.FontSize = 54;
        _label.FontWeight = FontWeights.Black;
        _label.FontFamily = new FontFamily("Segoe UI");
        _label.HorizontalAlignment = HorizontalAlignment.Center;
        _label.VerticalAlignment = VerticalAlignment.Center;
        _label.Foreground = new LinearGradientBrush(Color.FromRgb(0xC9, 0xB8, 0xFF), Color.FromRgb(0x8F, 0xE6, 0xFF), 0);
        var host = new Border
        {
            Width = 512, Height = 128, Background = Brushes.Transparent,
            Child = new Viewbox { Child = _label, Stretch = Stretch.Uniform, Margin = new Thickness(18, 10, 18, 10) },
        };

        var brush = _labelBrush;
        var mat = new MaterialGroup();
        mat.Children.Add(new DiffuseMaterial(brush));
        mat.Children.Add(new EmissiveMaterial(brush));

        var group = new Model3DGroup();
        const int n = 26;
        for (int i = 0; i < n; i++)
        {
            var a = i * Math.PI * 2 / 9.0;
            var y = -5.0 + i * 0.42;
            var r = 6.2;
            var plane = new MeshGeometry3D();
            double w = 2.0, h = 0.5;
            plane.Positions = new Point3DCollection { new(-w / 2, -h / 2, 0), new(w / 2, -h / 2, 0), new(w / 2, h / 2, 0), new(-w / 2, h / 2, 0) };
            plane.TextureCoordinates = new PointCollection { new(0, 1), new(1, 1), new(1, 0), new(0, 0) };
            plane.TriangleIndices = new Int32Collection { 0, 1, 2, 0, 2, 3 };
            plane.Freeze();

            var tg = new Transform3DGroup();
            tg.Children.Add(new RotateTransform3D(new AxisAngleRotation3D(new Vector3D(0, 1, 0), -a * 180 / Math.PI + 90)));
            tg.Children.Add(new TranslateTransform3D(Math.Cos(a) * r, y, Math.Sin(a) * r));
            group.Children.Add(new GeometryModel3D(plane, mat) { BackMaterial = mat, Transform = tg });
        }
        var t = new Transform3DGroup();
        t.Children.Add(new RotateTransform3D(_helixRot));
        t.Children.Add(new TranslateTransform3D(_corePos.X, _corePos.Y, _corePos.Z - 1));
        group.Transform = t;
        Add(group);
        return host;
    }

    private void BuildWave()
    {
        var mat = new EmissiveMaterial(_waveBrush);
        var wave = new GeometryModel3D(Torus(1, 0.03, 128, 8), mat) { BackMaterial = mat };
        var tg = new Transform3DGroup();
        tg.Children.Add(new RotateTransform3D(new AxisAngleRotation3D(new Vector3D(1, 0, 0), 75)));
        tg.Children.Add(_waveScale);
        tg.Children.Add(new TranslateTransform3D(_corePos.X, _corePos.Y, _corePos.Z));
        wave.Transform = tg;
        Add(wave);
    }

    private void BuildDebris(Random rnd)
    {
        Color[] pal = { Violet, Cyan, Pink };
        (MeshGeometry3D mesh, Point3D at, double speed)[] big =
        {
            (Torus(1.5, 0.42, 64, 28), new Point3D(-8.5, -3.8, -5), 30),
            (Octahedron(1.1), new Point3D(-3.5, 4.6, -8), 38),
            (Icosahedron(0.9), new Point3D(-10, 3.2, -10), 26),
        };
        for (int i = 0; i < big.Length; i++) AddSpinner(big[i].mesh, pal[i % 3], big[i].at, big[i].speed, rnd);

        for (int i = 0; i < 26; i++)
        {
            var p = new Point3D(rnd.NextDouble() * 28 - 14, rnd.NextDouble() * 14 - 6, -4 - rnd.NextDouble() * 14);
            var m = (i % 3) switch
            {
                0 => Octahedron(0.2 + rnd.NextDouble() * 0.3),
                1 => Icosahedron(0.18 + rnd.NextDouble() * 0.3),
                _ => Torus(0.25 + rnd.NextDouble() * 0.2, 0.06, 24, 8),
            };
            AddSpinner(m, pal[i % 3], p, 40 + rnd.NextDouble() * 90, rnd);
        }
    }

    private void AddSpinner(MeshGeometry3D mesh, Color c, Point3D home, double speed, Random rnd)
    {
        var axis = new Vector3D(rnd.NextDouble() - 0.5, rnd.NextDouble() - 0.5, rnd.NextDouble() - 0.5);
        axis.Normalize();
        var s = new Spinner
        {
            Rot = new AxisAngleRotation3D(axis, rnd.NextDouble() * 360),
            Move = new TranslateTransform3D(home.X, home.Y, home.Z),
            Speed = speed, Phase = rnd.NextDouble() * 6.28, BobAmp = 0.2 + rnd.NextDouble() * 0.5, Home = home,
        };
        var mat = Mat(c);
        var tg = new Transform3DGroup();
        tg.Children.Add(new RotateTransform3D(s.Rot));
        tg.Children.Add(s.Move);
        Add(new GeometryModel3D(mesh, mat) { BackMaterial = mat, Transform = tg });
        _debris.Add(s);
    }

    // ================= Animazione =================

    private void OnFrame(object? sender, EventArgs e)
    {
        var now = DateTime.Now;
        var dt = Math.Min(0.05, (now - _last).TotalSeconds);
        _last = now;
        _t += dt;
        _boost = 1 + (_boost - 1) * Math.Exp(-dt * 2.0);
        _pulse *= Math.Exp(-dt * 4);
        var sp = dt * _boost;

        // Nucleo: battito cardiaco (doppio colpo) + impulsi
        var beat = Math.Pow(Math.Max(0, Math.Sin(_t * (_angry ? 9 : 2.4))), 12) * 0.12;
        var sc = 1 + beat + _pulse * 0.35;
        _coreScale.ScaleX = _coreScale.ScaleY = _coreScale.ScaleZ = sc;
        _coreRot.Angle += 35 * sp;
        for (int i = 0; i < _ringRots.Length; i++) _ringRots[i].Angle += (i % 2 == 0 ? 1 : -1) * (50 + i * 18) * sp;
        _satRot.Angle += 45 * sp;
        _holoRot.Angle += 9 * sp;
        _knotRot.Angle += 22 * sp;
        _dnaRot.Angle += 30 * sp;
        _blink.Color = (int)(_t * 3) % 2 == 0 ? Color.FromRgb(0xFF, 0x10, 0x30) : Color.FromRgb(0x30, 0, 0);
        UpdateCars(dt, Math.Min(_boost, 4));
        foreach (var d in _drones)
        {
            var x = ((_t * d.speed * Math.Min(_boost, 4) + d.phase) % 40) - 20;
            if (d.speed < 0) x = -x;
            d.move.OffsetX = x;
            d.move.OffsetY = d.y + Math.Sin(_t * 1.7 + d.phase) * 0.4;
            d.move.OffsetZ = d.z;
            d.bank.Angle = Math.Sin(_t * 1.1 + d.phase) * 12;
            foreach (var r in d.rotors) r.Angle = (r.Angle + 1500 * dt) % 360;
        }
        _helixRot.Angle -= 14 * sp;
        _starRot.Angle += 0.8 * sp;
        _coreLight.Range = 9 + _pulse * 10 + beat * 20;

        // Griglia che scorre
        _gridMove.OffsetZ = (_t * 2.2 * Math.Min(_boost, 4)) % 2.0;

        // Detriti
        foreach (var d in _debris)
        {
            d.Rot.Angle = (d.Rot.Angle + d.Speed * sp) % 360;
            d.Move.OffsetY = d.Home.Y + Math.Sin(_t * 0.9 + d.Phase) * d.BobAmp;
            d.Move.OffsetX = d.Home.X + Math.Cos(_t * 0.5 + d.Phase) * d.BobAmp * 0.5;
        }

        // Onda d'urto
        if (_wave < 1)
        {
            _wave = Math.Min(1, _wave + dt * 0.9);
            var r = 0.5 + _wave * 14;
            _waveScale.ScaleX = _waveScale.ScaleY = _waveScale.ScaleZ = r;
            var a = (byte)(255 * (1 - _wave) * (1 - _wave));
            _waveBrush.Color = _angry ? Color.FromArgb(a, 255, 40, 40) : Color.FromArgb(a, 0x9F, 0x8C, 0xFF);
        }
        else { _waveBrush.Color = Colors.Transparent; _waveScale.ScaleX = _waveScale.ScaleY = _waveScale.ScaleZ = 0.001; }

        // Camera: intro da lontano, parallasse, respiro, tremolio in modalità rabbia
        _intro = Math.Min(1, _intro + dt * 0.45);
        var ease = 1 - Math.Pow(1 - _intro, 4);
        _camX += (_tx - _camX) * Math.Min(1, dt * 3.5);
        _camY += (_ty - _camY) * Math.Min(1, dt * 3.5);
        var shake = _angry ? 0.25 : 0;
        var cx = _camX * 2.0 + Math.Sin(_t * 0.23) * 0.5 + (Random.Shared.NextDouble() - 0.5) * shake;
        var cy = -_camY * 1.2 + Math.Cos(_t * 0.19) * 0.35 + (Random.Shared.NextDouble() - 0.5) * shake;
        var cz = 60 - 46 * ease;
        _cam.Position = new Point3D(cx, cy + (1 - ease) * 6, cz);
        _cam.LookDirection = new Vector3D(-cx * 0.5, -(cy + (1 - ease) * 6) * 0.7, -cz);
        _cam.UpDirection = new Vector3D(Math.Sin(_t * 0.15) * 0.04 + (1 - ease) * 0.4, 1, 0);

        _lightA.Position = new Point3D(Math.Cos(_t * 0.5) * 9, 4, 6 + Math.Sin(_t * 0.5) * 3);
        _lightB.Position = new Point3D(Math.Sin(_t * 0.4) * 9, -3, 5 + Math.Cos(_t * 0.4) * 3);
    }

    private void BuildKnot()
    {
        // Nodo torico (3,7): ~9000 triangoli, cromato giallo/magenta
        var knot = new GeometryModel3D(TorusKnot(3, 7, 1.6, 0.6, 0.16, 520, 14), Mat(Pink, 0.35, 90));
        knot.BackMaterial = knot.Material;
        var tg = new Transform3DGroup();
        tg.Children.Add(new RotateTransform3D(_knotRot));
        tg.Children.Add(new TranslateTransform3D(-8.8, 3.6, -7));
        knot.Transform = tg;
        Add(knot);
    }

    private void BuildDrones(Random rnd)
    {
        var bodyMat = Mat(Color.FromRgb(0x20, 0x22, 0x2C), 0.1, 90, tint: false);
        var armMat = Mat(Color.FromRgb(0x35, 0x38, 0x44), 0.1, 40, tint: false);
        var eye = Glow(Cyan);
        var blinkMat = new MaterialGroup { Children = { new DiffuseMaterial(Brushes.Black), new EmissiveMaterial(_blink) } };
        var rotorMat = Glow(Color.FromArgb(0x70, 0x9F, 0xF8, 0xFF));

        for (int i = 0; i < 4; i++)
        {
            var g = new Model3DGroup();
            var body = new MeshGeometry3D();
            AddBox(body, new Point3D(0, 0, 0), new Vector3D(0.9, 0.22, 0.6));
            AddBox(body, new Point3D(0, 0.15, 0), new Vector3D(0.45, 0.12, 0.35));
            g.Children.Add(new GeometryModel3D(body, bodyMat));
            var arms = new MeshGeometry3D();
            AddBox(arms, new Point3D(0, 0, 0), new Vector3D(2.0, 0.06, 0.08));
            AddBox(arms, new Point3D(0, 0, 0), new Vector3D(0.08, 0.06, 1.6));
            g.Children.Add(new GeometryModel3D(arms, armMat));
            var eyes = new MeshGeometry3D();
            AddBox(eyes, new Point3D(0.46, 0.02, 0.15), new Vector3D(0.04, 0.06, 0.12));
            AddBox(eyes, new Point3D(0.46, 0.02, -0.15), new Vector3D(0.04, 0.06, 0.12));
            g.Children.Add(new GeometryModel3D(eyes, eye));
            var tail = new MeshGeometry3D();
            AddBox(tail, new Point3D(-0.48, 0.05, 0), new Vector3D(0.06, 0.06, 0.06));
            g.Children.Add(new GeometryModel3D(tail, blinkMat));

            var rotors = new List<AxisAngleRotation3D>();
            foreach (var (rx, rz) in new[] { (1.0, 0.0), (-1.0, 0.0), (0.0, 0.8), (0.0, -0.8) })
            {
                var disc = new MeshGeometry3D();
                // pale dell'elica: due lame sottili
                AddBox(disc, new Point3D(0, 0, 0), new Vector3D(0.7, 0.01, 0.07));
                AddBox(disc, new Point3D(0, 0, 0), new Vector3D(0.07, 0.01, 0.7));
                var spin = new AxisAngleRotation3D(new Vector3D(0, 1, 0), rnd.NextDouble() * 360);
                rotors.Add(spin);
                g.Children.Add(new GeometryModel3D(disc, rotorMat)
                {
                    BackMaterial = rotorMat,
                    Transform = new Transform3DGroup { Children = { new RotateTransform3D(spin), new TranslateTransform3D(rx, 0.12, rz) } },
                });
            }

            var bank = new AxisAngleRotation3D(new Vector3D(1, 0, 0), 0);
            var move = new TranslateTransform3D();
            double speed = (2.2 + rnd.NextDouble() * 2) * (i % 2 == 0 ? 1 : -1);
            g.Transform = new Transform3DGroup
            {
                Children = { new ScaleTransform3D(0.8, 0.8, 0.8), new RotateTransform3D(new AxisAngleRotation3D(new Vector3D(0, 1, 0), speed > 0 ? 0 : 180)), new RotateTransform3D(bank), move },
            };
            _drones.Add((move, bank, speed, -1.5 + i * 1.9, -3 - rnd.NextDouble() * 5, i * 10.0, rotors));
            Add(g);
        }
    }

    private void BuildDna()
    {
        // Doppia elica: 2 filamenti di 44 gemme + pioli che le collegano
        var a = new Model3DGroup();
        var matA = Mat(Cyan, 0.7, 60);
        var matB = Mat(Violet, 0.7, 60);
        var rung = new MeshGeometry3D();
        var gemA = Icosahedron(0.17);
        var gemB = Octahedron(0.16);
        for (int i = 0; i < 44; i++)
        {
            double y = -7 + i * 0.32, ang = i * 0.42;
            var pa = new Point3D(Math.Cos(ang) * 1.1, y, Math.Sin(ang) * 1.1);
            var pb = new Point3D(-pa.X, y, -pa.Z);
            a.Children.Add(new GeometryModel3D(gemA, matA) { Transform = new TranslateTransform3D((Vector3D)pa) });
            a.Children.Add(new GeometryModel3D(gemB, matB) { Transform = new TranslateTransform3D((Vector3D)pb) });
            if (i % 2 == 0)
                for (int k = 1; k < 6; k++)
                {
                    var tt = k / 6.0;
                    AddBox(rung, new Point3D(pa.X + (pb.X - pa.X) * tt, y, pa.Z + (pb.Z - pa.Z) * tt), new Vector3D(0.07, 0.07, 0.07));
                }
        }
        rung.Freeze();
        a.Children.Add(new GeometryModel3D(rung, Glow(Pink)));
        a.Transform = new Transform3DGroup { Children = { new RotateTransform3D(_dnaRot), new RotateTransform3D(new AxisAngleRotation3D(new Vector3D(0, 0, 1), -12)), new TranslateTransform3D(11.5, 0.5, -6) } };
        Add(a);
    }

    // ================= Mesh =================

    private static List<Point3D[]> IcoSphereTris(int subdiv)
    {
        var ico = Icosahedron(1);
        var tris = new List<Point3D[]>();
        for (int i = 0; i < ico.Positions.Count; i += 3)
            tris.Add(new[] { ico.Positions[i], ico.Positions[i + 1], ico.Positions[i + 2] });
        static Point3D N(Point3D p) { var v = (Vector3D)p; v.Normalize(); return (Point3D)v; }
        static Point3D Mid(Point3D a, Point3D b) => N(new Point3D((a.X + b.X) / 2, (a.Y + b.Y) / 2, (a.Z + b.Z) / 2));
        for (int s = 0; s < subdiv; s++)
        {
            var next = new List<Point3D[]>();
            foreach (var t in tris)
            {
                Point3D a = N(t[0]), b = N(t[1]), c = N(t[2]);
                Point3D ab = Mid(a, b), bc = Mid(b, c), ca = Mid(c, a);
                next.Add(new[] { a, ab, ca }); next.Add(new[] { ab, b, bc });
                next.Add(new[] { ca, bc, c }); next.Add(new[] { ab, bc, ca });
            }
            tris = next;
        }
        return tris;
    }

    /// <summary>Icosfera suddivisa dove ogni faccia diventa una punta piramidale.</summary>
    private static MeshGeometry3D SpikyBall(double r, int subdiv, double spike)
    {
        var m = new MeshGeometry3D();
        int k = 0;
        foreach (var t in IcoSphereTris(subdiv))
        {
            var c = new Point3D((t[0].X + t[1].X + t[2].X) / 3, (t[0].Y + t[1].Y + t[2].Y) / 3, (t[0].Z + t[1].Z + t[2].Z) / 3);
            var dir = (Vector3D)c; dir.Normalize();
            var apex = (Point3D)(dir * r * (1 + spike * (0.5 + 0.5 * Math.Abs(Math.Sin(k * 12.9898) ))));
            k++;
            Point3D a = (Point3D)((Vector3D)t[0] * r), b = (Point3D)((Vector3D)t[1] * r), cc = (Point3D)((Vector3D)t[2] * r);
            foreach (var p in new[] { a, b, apex, b, cc, apex, cc, a, apex })
            {
                m.TriangleIndices.Add(m.Positions.Count);
                m.Positions.Add(p);
            }
        }
        m.Freeze();
        return m;
    }

    private static MeshGeometry3D TorusKnot(int p, int q, double R, double r, double tube, int seg, int sides)
    {
        Point3D Curve(double u)
        {
            double cr = R + r * Math.Cos(q * u);
            return new Point3D(cr * Math.Cos(p * u), cr * Math.Sin(p * u), r * Math.Sin(q * u));
        }
        var m = new MeshGeometry3D();
        for (int i = 0; i <= seg; i++)
        {
            double u = i * 2 * Math.PI / seg;
            var c = Curve(u);
            var tan = Curve(u + 0.001) - c; tan.Normalize();
            var nrm = (Vector3D)c; nrm = Vector3D.CrossProduct(tan, Vector3D.CrossProduct(nrm, tan)); nrm.Normalize();
            var bin = Vector3D.CrossProduct(tan, nrm);
            for (int j = 0; j <= sides; j++)
            {
                double w = j * 2 * Math.PI / sides;
                var n = nrm * Math.Cos(w) + bin * Math.Sin(w);
                m.Positions.Add(c + n * tube);
                m.Normals.Add(n);
            }
        }
        int row = sides + 1;
        for (int i = 0; i < seg; i++)
            for (int j = 0; j < sides; j++)
            {
                int a = i * row + j, b = a + row;
                m.TriangleIndices.Add(a); m.TriangleIndices.Add(b); m.TriangleIndices.Add(a + 1);
                m.TriangleIndices.Add(a + 1); m.TriangleIndices.Add(b); m.TriangleIndices.Add(b + 1);
            }
        m.Freeze();
        return m;
    }

    private static void AddQuad(MeshGeometry3D m, Point3D c, double s)
    {
        int b = m.Positions.Count;
        m.Positions.Add(new Point3D(c.X - s, c.Y - s, c.Z));
        m.Positions.Add(new Point3D(c.X + s, c.Y - s, c.Z));
        m.Positions.Add(new Point3D(c.X + s, c.Y + s, c.Z));
        m.Positions.Add(new Point3D(c.X - s, c.Y + s, c.Z));
        foreach (var i in new[] { 0, 1, 2, 0, 2, 3, 0, 2, 1, 0, 3, 2 }) m.TriangleIndices.Add(b + i);
    }

    private static void AddBox(MeshGeometry3D m, Point3D c, Vector3D size)
    {
        double x = size.X / 2, y = size.Y / 2, z = size.Z / 2;
        int b = m.Positions.Count;
        for (int i = 0; i < 8; i++)
            m.Positions.Add(new Point3D(c.X + ((i & 1) == 0 ? -x : x), c.Y + ((i & 2) == 0 ? -y : y), c.Z + ((i & 4) == 0 ? -z : z)));
        int[] f = { 0,2,3, 0,3,1, 4,5,7, 4,7,6, 0,1,5, 0,5,4, 2,6,7, 2,7,3, 0,4,6, 0,6,2, 1,3,7, 1,7,5 };
        foreach (var i in f) m.TriangleIndices.Add(b + i);
    }

    private static void AddDisc(MeshGeometry3D m, Point3D c, double r, int seg)
    {
        int b = m.Positions.Count;
        m.Positions.Add(c);
        for (int i = 0; i <= seg; i++)
        {
            var a = i * Math.PI * 2 / seg;
            m.Positions.Add(new Point3D(c.X + Math.Cos(a) * r, c.Y + Math.Sin(a) * r, c.Z));
        }
        for (int i = 1; i <= seg; i++)
        {
            m.TriangleIndices.Add(b); m.TriangleIndices.Add(b + i); m.TriangleIndices.Add(b + i + 1);
        }
    }

    private static MeshGeometry3D Faceted(Point3D[] v, int[] tris)
    {
        var m = new MeshGeometry3D();
        for (int i = 0; i < tris.Length; i++) { m.Positions.Add(v[tris[i]]); m.TriangleIndices.Add(i); }
        m.Freeze();
        return m;
    }

    private static MeshGeometry3D Icosahedron(double r)
    {
        double t = (1 + Math.Sqrt(5)) / 2;
        var raw = new (double, double, double)[]
        {
            (-1, t, 0), (1, t, 0), (-1, -t, 0), (1, -t, 0), (0, -1, t), (0, 1, t),
            (0, -1, -t), (0, 1, -t), (t, 0, -1), (t, 0, 1), (-t, 0, -1), (-t, 0, 1),
        };
        var s = r / Math.Sqrt(1 + t * t);
        var v = raw.Select(p => new Point3D(p.Item1 * s, p.Item2 * s, p.Item3 * s)).ToArray();
        int[] f =
        {
            0,11,5, 0,5,1, 0,1,7, 0,7,10, 0,10,11, 1,5,9, 5,11,4, 11,10,2, 10,7,6, 7,1,8,
            3,9,4, 3,4,2, 3,2,6, 3,6,8, 3,8,9, 4,9,5, 2,4,11, 6,2,10, 8,6,7, 9,8,1,
        };
        return Faceted(v, f);
    }

    private static MeshGeometry3D Octahedron(double r)
    {
        var v = new[]
        {
            new Point3D(r, 0, 0), new Point3D(-r, 0, 0), new Point3D(0, r * 1.3, 0),
            new Point3D(0, -r * 1.3, 0), new Point3D(0, 0, r), new Point3D(0, 0, -r),
        };
        int[] f = { 2,4,0, 2,1,4, 2,5,1, 2,0,5, 3,0,4, 3,4,1, 3,1,5, 3,5,0 };
        return Faceted(v, f);
    }

    private static MeshGeometry3D Torus(double R, double r, int seg, int sides)
    {
        var m = new MeshGeometry3D();
        for (int i = 0; i <= seg; i++)
        {
            double u = i * 2 * Math.PI / seg;
            for (int j = 0; j <= sides; j++)
            {
                double w = j * 2 * Math.PI / sides;
                var c = new Vector3D(Math.Cos(u), Math.Sin(u), 0);
                var n = c * Math.Cos(w) + new Vector3D(0, 0, Math.Sin(w));
                m.Positions.Add((Point3D)(c * R + n * r));
                m.Normals.Add(n);
            }
        }
        int row = sides + 1;
        for (int i = 0; i < seg; i++)
            for (int j = 0; j < sides; j++)
            {
                int a = i * row + j, b = a + row;
                m.TriangleIndices.Add(a); m.TriangleIndices.Add(b); m.TriangleIndices.Add(a + 1);
                m.TriangleIndices.Add(a + 1); m.TriangleIndices.Add(b); m.TriangleIndices.Add(b + 1);
            }
        m.Freeze();
        return m;
    }
}
