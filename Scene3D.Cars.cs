using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Media3D;

namespace Ripetitore;

/// <summary>Macchine volanti 3D, auto della polizia con sirena, anello di cubi-dati.</summary>
public sealed partial class Scene3D
{
    private sealed class Car
    {
        public required TranslateTransform3D Move;
        public required AxisAngleRotation3D Roll;
        public required AxisAngleRotation3D Pitch;
        public double Speed, Y, Z, Phase, X;
        public bool Police;
    }

    private readonly List<Car> _cars = new();
    private readonly SolidColorBrush _sirenRed = new(Colors.Red), _sirenBlue = new(Colors.Blue);
    private readonly SolidColorBrush _jet = new(Color.FromRgb(0x40, 0xE0, 0xFF));
    private readonly AxisAngleRotation3D _cubeRot = new(new Vector3D(0.2, 1, 0.1), 0);
    private readonly List<ScaleTransform3D> _cubePulse = new();
    private double _carT;

    /// <summary>Quanto è vicina al centro dello schermo l'auto della polizia (0..1), per la sirena a schermo.</summary>
    public double PoliceNear { get; private set; }

    private void BuildCars(Random rnd)
    {
        (Color paint, Color accent)[] liveries =
        {
            (Color.FromRgb(0xFC, 0xD8, 0x0A), Color.FromRgb(0x10, 0x10, 0x10)),   // taxi giallo
            (Color.FromRgb(0xC8, 0x00, 0x5A), Cyan),                              // magenta
            (Color.FromRgb(0x10, 0x14, 0x1C), Color.FromRgb(0xFF, 0x00, 0x3C)),   // nera con neon rosso
            (Color.FromRgb(0xB8, 0xC4, 0xD0), Cyan),                              // cromata
            (Color.FromRgb(0x00, 0x9C, 0xB8), Pink),                              // ciano
            (Color.FromRgb(0x5A, 0x10, 0xC0), Color.FromRgb(0xFF, 0x5C, 0xC8)),   // viola
            (Color.FromRgb(0xFC, 0xD8, 0x0A), Color.FromRgb(0x10, 0x10, 0x10)),   // altro taxi
        };

        for (int i = 0; i < liveries.Length + 1; i++)
        {
            bool police = i == liveries.Length;
            var (paint, accent) = police ? (Color.FromRgb(0xEE, 0xEE, 0xF2), Color.FromRgb(0x08, 0x10, 0x30)) : liveries[i];
            var model = BuildCarModel(paint, accent, police, rnd);

            var roll = new AxisAngleRotation3D(new Vector3D(1, 0, 0), 0);
            var pitch = new AxisAngleRotation3D(new Vector3D(0, 0, 1), 0);
            var move = new TranslateTransform3D();
            double dir = police ? 1 : (i % 2 == 0 ? 1 : -1);
            model.Transform = new Transform3DGroup
            {
                Children =
                {
                    new RotateTransform3D(roll), new RotateTransform3D(pitch),
                    new RotateTransform3D(new AxisAngleRotation3D(new Vector3D(0, 1, 0), dir > 0 ? 0 : 180)),
                    move,
                },
            };
            Add(model);
            _cars.Add(new Car
            {
                Move = move, Roll = roll, Pitch = pitch, Police = police,
                Speed = police ? 13 : (6 + rnd.NextDouble() * 7) * dir,
                Y = police ? 3.4 : -3.2 + (i % 4) * 2.3 + rnd.NextDouble(),
                Z = police ? -5 : -4 - rnd.NextDouble() * 12,
                Phase = rnd.NextDouble() * 60,
            });
        }
    }

    private Model3DGroup BuildCarModel(Color paint, Color accent, bool police, Random rnd)
    {
        var g = new Model3DGroup();
        var paintMat = Mat(paint, 0.15, 100);
        var darkMat = Mat(Color.FromRgb(0x12, 0x13, 0x18), 0.05, 60, tint: false);
        var glass = new MaterialGroup
        {
            Children =
            {
                new DiffuseMaterial(new SolidColorBrush(Color.FromArgb(0xC0, 0x08, 0x20, 0x30))),
                new SpecularMaterial(Brushes.White, 120),
                new EmissiveMaterial(new SolidColorBrush(Color.FromArgb(0x60, 0x00, 0x90, 0xB0))),
            },
        };
        var accentGlow = Glow(accent);
        var headlight = Glow(Color.FromRgb(0xF0, 0xFA, 0xFF));
        var tail = Glow(Color.FromRgb(0xFF, 0x10, 0x30));
        var jetMat = new MaterialGroup { Children = { new DiffuseMaterial(Brushes.Black), new EmissiveMaterial(_jet) } };

        // Carrozzeria a cuneo: il muso si abbassa e si stringe
        g.Children.Add(new GeometryModel3D(Prism(
            new Point3D(-1.25, -0.18, -0.48), new Point3D(-1.25, 0.2, -0.48), new Point3D(-1.25, 0.2, 0.48), new Point3D(-1.25, -0.18, 0.48),
            new Point3D(1.35, -0.12, -0.32), new Point3D(1.35, 0.02, -0.32), new Point3D(1.35, 0.02, 0.32), new Point3D(1.35, -0.12, 0.32)), paintMat)
        { BackMaterial = paintMat });

        // Abitacolo in vetro
        g.Children.Add(new GeometryModel3D(Prism(
            new Point3D(-0.7, 0.2, -0.36), new Point3D(-0.55, 0.5, -0.26), new Point3D(-0.55, 0.5, 0.26), new Point3D(-0.7, 0.2, 0.36),
            new Point3D(0.6, 0.15, -0.3), new Point3D(0.15, 0.45, -0.22), new Point3D(0.15, 0.45, 0.22), new Point3D(0.6, 0.15, 0.3)), glass)
        { BackMaterial = glass });

        // Pod laterali dei propulsori + ugelli che brillano
        var pods = new MeshGeometry3D();
        AddBox(pods, new Point3D(-0.55, -0.05, 0.62), new Vector3D(1.1, 0.26, 0.26));
        AddBox(pods, new Point3D(-0.55, -0.05, -0.62), new Vector3D(1.1, 0.26, 0.26));
        AddBox(pods, new Point3D(-0.55, -0.05, 0), new Vector3D(0.5, 0.08, 1.1));
        g.Children.Add(new GeometryModel3D(pods, darkMat));
        foreach (var z in new[] { 0.62, -0.62 })
        {
            var jet = Octahedron(0.16);
            g.Children.Add(new GeometryModel3D(jet, jetMat)
            {
                Transform = new Transform3DGroup { Children = { new ScaleTransform3D(2.6, 0.8, 0.8), new TranslateTransform3D(-1.25, -0.05, z) } },
            });
            g.Children.Add(new GeometryModel3D(Trail(4.5, 0.18), TrailMat(Color.FromRgb(0x40, 0xE0, 0xFF)))
            { Transform = new TranslateTransform3D(-1.3, -0.05, z) });
        }

        // Fari, stop, filetto neon laterale, luce sotto la scocca
        var lights = new MeshGeometry3D();
        AddBox(lights, new Point3D(1.34, -0.04, 0.2), new Vector3D(0.03, 0.05, 0.16));
        AddBox(lights, new Point3D(1.34, -0.04, -0.2), new Vector3D(0.03, 0.05, 0.16));
        g.Children.Add(new GeometryModel3D(lights, headlight));
        var tails = new MeshGeometry3D();
        AddBox(tails, new Point3D(-1.26, 0.08, 0), new Vector3D(0.03, 0.05, 0.86));
        g.Children.Add(new GeometryModel3D(tails, tail));
        var stripe = new MeshGeometry3D();
        AddBox(stripe, new Point3D(0.05, 0.0, 0.47), new Vector3D(2.2, 0.035, 0.02));
        AddBox(stripe, new Point3D(0.05, 0.0, -0.47), new Vector3D(2.2, 0.035, 0.02));
        g.Children.Add(new GeometryModel3D(stripe, accentGlow));
        var under = new MeshGeometry3D();
        AddBox(under, new Point3D(0, -0.22, 0), new Vector3D(2.0, 0.01, 0.8));
        var underMat = Glow(Color.FromArgb(0x90, accent.R, accent.G, accent.B));
        g.Children.Add(new GeometryModel3D(under, underMat) { BackMaterial = underMat });

        // Fascio dei fari davanti
        g.Children.Add(new GeometryModel3D(Trail(-3.2, 0.25), TrailMat(Color.FromRgb(0xD0, 0xF0, 0xFF), 0x50))
        { Transform = new TranslateTransform3D(1.36, -0.04, 0) });

        if (police)
        {
            var barR = new MeshGeometry3D(); AddBox(barR, new Point3D(-0.3, 0.55, 0.13), new Vector3D(0.18, 0.08, 0.2));
            var barB = new MeshGeometry3D(); AddBox(barB, new Point3D(-0.3, 0.55, -0.13), new Vector3D(0.18, 0.08, 0.2));
            g.Children.Add(new GeometryModel3D(barR, new EmissiveMaterial(_sirenRed)));
            g.Children.Add(new GeometryModel3D(barB, new EmissiveMaterial(_sirenBlue)));
            var band = new MeshGeometry3D(); AddBox(band, new Point3D(0.1, -0.02, 0), new Vector3D(1.6, 0.08, 0.99));
            g.Children.Add(new GeometryModel3D(band, Mat(Color.FromRgb(0x10, 0x30, 0xA0), 0.3, 60, tint: false)));
        }
        return g;
    }

    private void BuildCubeRing(Random rnd)
    {
        // Anello di 72 cubi-dati che orbitano intorno al nucleo, pulsano a onda
        var group = new Model3DGroup();
        Color[] pal = { Cyan, Pink, Violet };
        for (int i = 0; i < 72; i++)
        {
            var a = i * Math.PI * 2 / 72;
            var r = 6.0 + Math.Sin(i * 0.7) * 0.35;
            var mesh = new MeshGeometry3D();
            AddBox(mesh, new Point3D(0, 0, 0), new Vector3D(0.16, 0.16, 0.16));
            var pulse = new ScaleTransform3D(1, 1, 1);
            _cubePulse.Add(pulse);
            var mat = i % 5 == 0 ? Glow(pal[i % 3]) : Mat(pal[i % 3], 0.5, 40);
            group.Children.Add(new GeometryModel3D(mesh, mat)
            {
                Transform = new Transform3DGroup
                {
                    Children =
                    {
                        pulse,
                        new RotateTransform3D(new AxisAngleRotation3D(new Vector3D(rnd.NextDouble(), 1, rnd.NextDouble()), rnd.NextDouble() * 360)),
                        new TranslateTransform3D(Math.Cos(a) * r, Math.Sin(i * 1.3) * 0.25, Math.Sin(a) * r),
                    },
                },
            });
        }
        group.Transform = new Transform3DGroup
        {
            Children =
            {
                new RotateTransform3D(_cubeRot),
                new RotateTransform3D(new AxisAngleRotation3D(new Vector3D(1, 0, 0.3), 22)),
                new TranslateTransform3D(_corePos.X, _corePos.Y, _corePos.Z),
            },
        };
        Add(group);
    }

    private void UpdateCars(double dt, double boost)
    {
        _carT += dt * boost;
        _cubeRot.Angle += 16 * dt * boost;
        for (int i = 0; i < _cubePulse.Count; i++)
        {
            var s = 1 + Math.Pow(Math.Max(0, Math.Sin(_t * 3 - i * 0.35)), 6) * 1.2;
            _cubePulse[i].ScaleX = _cubePulse[i].ScaleY = _cubePulse[i].ScaleZ = s;
        }

        var siren = (int)(_t * 8) % 2 == 0;
        _sirenRed.Color = siren ? Color.FromRgb(0xFF, 0x10, 0x20) : Color.FromRgb(0x30, 0, 0);
        _sirenBlue.Color = siren ? Color.FromRgb(0, 0, 0x30) : Color.FromRgb(0x20, 0x50, 0xFF);
        var j = 0.7 + 0.3 * Math.Sin(_t * 40);
        _jet.Color = Color.FromRgb((byte)(0x40 * j), (byte)(0xE0 * j), (byte)(0xFF * j));

        const double span = 60;
        Car? lead = null;
        foreach (var c in _cars)
        {
            if (c.Police) continue;
            c.X = ((_carT * c.Speed + c.Phase) % span + span) % span - span / 2;
            if (lead == null && c.Speed > 0) lead = c;
            Place(c);
        }
        // La polizia insegue la prima auto che va verso destra
        foreach (var c in _cars.Where(c => c.Police))
        {
            if (lead != null) { c.X = lead.X - 5.5; c.Y = lead.Y + Math.Sin(_t * 2) * 0.3; c.Z = lead.Z + 0.8; }
            Place(c);
            PoliceNear = Math.Exp(-c.X * c.X / 60.0);
        }
    }

    private void Place(Car c)
    {
        c.Move.OffsetX = c.X;
        c.Move.OffsetY = c.Y + Math.Sin(_t * 1.3 + c.Phase) * 0.25;
        c.Move.OffsetZ = c.Z;
        c.Roll.Angle = Math.Sin(_t * 0.9 + c.Phase) * 10;
        c.Pitch.Angle = Math.Cos(_t * 1.3 + c.Phase) * 3;
    }

    // --------- mesh di supporto ---------

    /// <summary>Solido a 8 vertici: faccia posteriore a,b,c,d e anteriore e,f,g,h (stesso ordine).</summary>
    private static MeshGeometry3D Prism(Point3D a, Point3D b, Point3D c, Point3D d, Point3D e, Point3D f, Point3D g, Point3D h)
    {
        var v = new[] { a, b, c, d, e, f, g, h };
        int[] tris =
        {
            0,2,1, 0,3,2,   4,5,6, 4,6,7,   0,1,5, 0,5,4,
            1,2,6, 1,6,5,   2,3,7, 2,7,6,   3,0,4, 3,4,7,
        };
        var m = new MeshGeometry3D();
        foreach (var i in tris) { m.TriangleIndices.Add(m.Positions.Count); m.Positions.Add(v[i]); }
        m.Freeze();
        return m;
    }

    /// <summary>Scia luminosa: due piani incrociati con coordinate texture per una sfumatura.</summary>
    private static MeshGeometry3D Trail(double length, double width)
    {
        var m = new MeshGeometry3D();
        double x1 = -length;
        void Quad(Point3D p0, Point3D p1, Point3D p2, Point3D p3)
        {
            int b = m.Positions.Count;
            m.Positions.Add(p0); m.Positions.Add(p1); m.Positions.Add(p2); m.Positions.Add(p3);
            m.TextureCoordinates.Add(new Point(0, 0)); m.TextureCoordinates.Add(new Point(1, 0));
            m.TextureCoordinates.Add(new Point(1, 1)); m.TextureCoordinates.Add(new Point(0, 1));
            foreach (var i in new[] { 0, 1, 2, 0, 2, 3, 0, 2, 1, 0, 3, 2 }) m.TriangleIndices.Add(b + i);
        }
        Quad(new Point3D(0, -width, 0), new Point3D(x1, -width * 0.2, 0), new Point3D(x1, width * 0.2, 0), new Point3D(0, width, 0));
        Quad(new Point3D(0, 0, -width), new Point3D(x1, 0, -width * 0.2), new Point3D(x1, 0, width * 0.2), new Point3D(0, 0, width));
        m.Freeze();
        return m;
    }

    private static Material TrailMat(Color c, byte alpha = 0xD0)
    {
        var brush = new LinearGradientBrush(Color.FromArgb(alpha, c.R, c.G, c.B), Color.FromArgb(0, c.R, c.G, c.B), new Point(0, 0.5), new Point(1, 0.5));
        brush.Freeze();
        // Solo emissivo: in WPF si somma a ciò che c'è dietro, quindi le parti trasparenti restano invisibili
        return new EmissiveMaterial(brush);
    }
}
