using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;

namespace BullBox.Core;

/// <summary>Lage der Kamera in Modellkoordinaten: Achsen des Bildes nach rechts, nach oben und zum Betrachter, dazu ihr Standort.</summary>
public readonly record struct CameraPose(Vec3 Right, Vec3 Up, Vec3 Back, Vec3 Position)
{
    /// <summary>
    /// Kamera zu einer Ansicht, die das Modell um center dreht. axisX/Y/Z sind die gedrehten Modellachsen im Bild,
    /// pan ist die Verschiebung des Modells nach rechts und oben.
    /// </summary>
    public static CameraPose FromView(Vec3 axisX, Vec3 axisY, Vec3 axisZ, Vec3 center, Pt pan, double distance)
    {
        Vec3 right = new(axisX.X, axisY.X, axisZ.X), up = new(axisX.Y, axisY.Y, axisZ.Y), back = new(axisX.Z, axisY.Z, axisZ.Z);
        return new CameraPose(right, up, back, center - right * pan.X - up * pan.Y + back * distance);
    }

    /// <summary>Umkehrung von <see cref="FromView"/>: Verschiebung und Abstand für ein Modell, das um center gedreht wird.</summary>
    public (Pt Pan, double Distance) ToView(Vec3 center)
    {
        Vec3 p = Position - center;
        return (new Pt(-Vec3.Dot(p, Right), -Vec3.Dot(p, Up)), Vec3.Dot(p, Back));
    }

    /// <summary>Drehung des Modells im Bild als normiertes Quaternion.</summary>
    public (double X, double Y, double Z, double W) ModelRotation()
    {
        double m00 = Right.X, m11 = Up.Y, m22 = Back.Z, x, y, z, w;
        if (m00 + m11 + m22 > 0)
            (x, y, z, w) = (Back.Y - Up.Z, Right.Z - Back.X, Up.X - Right.Y, 1 + m00 + m11 + m22);
        else if (m00 >= m11 && m00 >= m22)
            (x, y, z, w) = (1 + m00 - m11 - m22, Right.Y + Up.X, Right.Z + Back.X, Back.Y - Up.Z);
        else if (m11 >= m22)
            (x, y, z, w) = (Right.Y + Up.X, 1 - m00 + m11 - m22, Up.Z + Back.Y, Right.Z - Back.X);
        else
            (x, y, z, w) = (Right.Z + Back.X, Up.Z + Back.Y, 1 - m00 - m11 + m22, Up.X - Right.Y);
        double length = Math.Sqrt(x * x + y * y + z * z + w * w);
        return (x / length, y / length, z / length, w / length);
    }

    internal double[] ToArray() => new[]
    {
        Right.X, Right.Y, Right.Z, 0, Up.X, Up.Y, Up.Z, 0, Back.X, Back.Y, Back.Z, 0, Position.X, Position.Y, Position.Z, 1,
    };

    internal static CameraPose FromArray(double[] m) =>
        new(new Vec3(m[0], m[1], m[2]), new Vec3(m[4], m[5], m[6]), new Vec3(m[8], m[9], m[10]), new Vec3(m[12], m[13], m[14]));
}

/// <summary>Eine Ansicht, die sich mit der 3D-Maus bewegen lässt.</summary>
public interface INavigationView
{
    /// <summary>true: räumlich und drehbar. false: Plan von oben, nur Verschieben und Zoomen.</summary>
    bool Is3D { get; }

    CameraPose Camera { get; set; }

    /// <summary>Halbe Breite und Höhe des Bildes: im Plan in Millimetern, räumlich in der Entfernung 1 von der Kamera.</summary>
    (double Width, double Height) HalfSize { get; }

    /// <summary>Setzt im Plan die halbe Breite des sichtbaren Ausschnitts; die Bildmitte bleibt stehen.</summary>
    void SetHalfWidth(double width);

    (Vec3 Min, Vec3 Max) Extents { get; }
}

/// <summary>
/// Verbindung zur Software von 3Dconnexion (NavLib, Teil von 3DxWare 10). Sie berechnet die Bewegung mit den Einstellungen,
/// die der Benutzer dort für BullBox gewählt hat, und fragt oder setzt dabei die Kamera der aktuellen Ansicht.
/// </summary>
public sealed class Navigation3D : IDisposable
{
    private const string Library = "TDxNavLib";
    private const int BoolType = 1, MatrixType = 7, BoxType = 11, FrustumType = 12, DoubleType = 4;
    private const int DataOffset = 8;
    private const int NoData = unchecked((int)0x80040078), Failed = unchecked((int)0x80040005);

    // Z zeigt in BullBox nach oben, in der NavLib zum Betrachter; Vorne liegt bei kleinem Y
    private static readonly double[] CoordinateSystem = { 1, 0, 0, 0, 0, 0, -1, 0, 0, 1, 0, 0, 0, 0, 0, 1 };
    private static readonly double[] FrontView = { 1, 0, 0, 0, 0, 0, 1, 0, 0, -1, 0, 0, 0, 0, 0, 1 };

    private readonly Dictionary<string, (Action<IntPtr>? Get, Action<IntPtr>? Set)> _properties;
    // Die Bibliothek hält diese Zeiger, solange die Verbindung offen ist
    private readonly Getter _getter;
    private readonly Setter _setter;
    private readonly List<IntPtr> _names = new();
    private ulong _handle;
    private bool _moving;
    private INavigationView? _view;

    public Navigation3D()
    {
        _getter = (_, name, value) => Call(name, value, false);
        _setter = (_, name, value) => Call(name, value, true);
        _properties = new()
        {
            ["coordinateSystem"] = (v => Write(v, MatrixType, CoordinateSystem), null),
            ["views.front"] = (v => Write(v, MatrixType, FrontView), null),
            ["model.unitsToMeters"] = (v => Write(v, DoubleType, 0.001), null),
            ["motion"] = (null, v => _moving = Marshal.ReadInt32(v, DataOffset) != 0),
            ["view.perspective"] = (v => Write(v, View.Is3D), null),
            ["view.rotatable"] = (v => Write(v, View.Is3D), null),
            ["view.affine"] = (v => Write(v, MatrixType, View.Camera.ToArray()),
                               v => View.Camera = CameraPose.FromArray(Read(v, MatrixType, 16))),
            ["view.extents"] = (GetExtents, SetExtents),
            ["view.frustum"] = (GetFrustum, null),
            ["model.extents"] = (GetModel, null),
        };
    }

    public bool IsConnected => _handle != 0;

    /// <summary>Die Ansicht, die gerade zu sehen ist. null, wenn es nichts zu bewegen gibt.</summary>
    public INavigationView? ActiveView
    {
        get => _view;
        set
        {
            if (ReferenceEquals(_view, value)) return;
            _view = value;
            if (value != null && !IsConnected) Connect();
            if (!IsConnected) return;
            WriteProperty("active", value != null);
            // Laufende Bewegung neu beginnen, damit die Kamera der neuen Ansicht gelesen wird
            if (_moving) WriteProperty("motion", false);
        }
    }

    /// <summary>Verbindet sich mit der 3Dconnexion-Software. Ohne sie bleibt alles beim Alten.</summary>
    public void Connect()
    {
        if (IsConnected) return;
        if (_names.Count == 0) _names.AddRange(_properties.Keys.Select(Marshal.StringToCoTaskMemUTF8));
        IntPtr get = Marshal.GetFunctionPointerForDelegate(_getter), set = Marshal.GetFunctionPointerForDelegate(_setter);
        Accessor[] accessors = _properties.Values.Select((p, i) => new Accessor
        {
            Name = _names[i],
            Get = p.Get == null ? IntPtr.Zero : get,
            Set = p.Set == null ? IntPtr.Zero : set,
        }).ToArray();
        var options = new CreateOptions { Size = (uint)Marshal.SizeOf<CreateOptions>() };
        try
        {
            if (NlCreate(out ulong handle, "BullBox", accessors, (nuint)accessors.Length, ref options) == 0) _handle = handle;
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            // 3Dconnexion-Software nicht oder in einer alten Fassung installiert
        }
    }

    public void Dispose()
    {
        if (IsConnected) NlClose(_handle);
        _handle = 0;
        foreach (IntPtr name in _names) Marshal.FreeCoTaskMem(name);
        _names.Clear();
    }

    // ---- Fragen und Antworten ----

    private INavigationView View => _view ?? throw new NoViewException();

    private int Call(IntPtr name, IntPtr value, bool set)
    {
        // Eine Ausnahme darf nicht in die fremde Bibliothek durchschlagen
        try
        {
            if (!_properties.TryGetValue(Marshal.PtrToStringUTF8(name) ?? "", out var property)) return NoData;
            Action<IntPtr>? action = set ? property.Set : property.Get;
            if (action == null) return NoData;
            action(value);
            return 0;
        }
        catch (NoViewException)
        {
            return NoData;
        }
        catch (Exception)
        {
            return Failed;
        }
    }

    private void GetExtents(IntPtr value)
    {
        if (View.Is3D) throw new NoViewException();
        var (w, h) = View.HalfSize;
        Write(value, BoxType, -w, -h, -1, w, h, 1);
    }

    private void SetExtents(IntPtr value)
    {
        if (View.Is3D) throw new NoViewException();
        double[] box = Read(value, BoxType, 6);
        View.SetHalfWidth((box[3] - box[0]) / 2);
    }

    private void GetFrustum(IntPtr value)
    {
        if (!View.Is3D) throw new NoViewException();
        var (w, h) = View.HalfSize;
        Write(value, FrustumType, -w, w, -h, h, 1, 100000);
    }

    private void GetModel(IntPtr value)
    {
        var (min, max) = View.Extents;
        Write(value, BoxType, min.X, min.Y, min.Z, max.X, max.Y, max.Z);
    }

    private static void Write(IntPtr value, bool data)
    {
        Marshal.WriteInt32(value, BoolType);
        Marshal.WriteInt32(value, DataOffset, data ? 1 : 0);
    }

    private static void Write(IntPtr value, int type, params double[] data)
    {
        if (!data.All(double.IsFinite)) throw new ArithmeticException();
        Marshal.WriteInt32(value, type);
        Marshal.Copy(data, 0, value + DataOffset, data.Length);
    }

    private static double[] Read(IntPtr value, int type, int count)
    {
        if (Marshal.ReadInt32(value) != type) throw new InvalidOperationException();
        var data = new double[count];
        Marshal.Copy(value + DataOffset, data, 0, count);
        return data.All(double.IsFinite) ? data : throw new ArithmeticException();
    }

    private void WriteProperty(string name, bool data)
    {
        IntPtr value = Marshal.AllocHGlobal(DataOffset + 16 * sizeof(double));
        try
        {
            Write(value, data);
            NlWriteValue(_handle, name, value);
        }
        finally
        {
            Marshal.FreeHGlobal(value);
        }
    }

    private sealed class NoViewException : Exception { }

    // ---- Schnittstelle der Bibliothek (64 Bit) ----

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int Getter(ulong parameter, IntPtr name, IntPtr value);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int Setter(ulong parameter, IntPtr name, IntPtr value);

    [StructLayout(LayoutKind.Sequential)]
    private struct Accessor
    {
        public IntPtr Name;
        public IntPtr Get;
        public IntPtr Set;
        public ulong Parameter;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CreateOptions
    {
        public uint Size;
        public byte MultiThreaded; // 0: Rückfragen kommen auf dem Faden der Oberfläche
        public int Options;
    }

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl), DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern int NlCreate(out ulong handle, [MarshalAs(UnmanagedType.LPUTF8Str)] string application,
        [In] Accessor[] accessors, nuint count, ref CreateOptions options);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl), DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern int NlClose(ulong handle);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl), DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern int NlWriteValue(ulong handle, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, IntPtr value);
}
