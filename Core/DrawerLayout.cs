using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace BullBox.Core;

/// <summary>Eine gewünschte Aufteilung geht so nicht; die Meldung ist für den Benutzer.</summary>
public sealed class LayoutException : Exception
{
    public LayoutException(string message) : base(message) { }
}

/// <summary>Richtung der Teilung: Spalten werden durch Längswände getrennt, Reihen durch Querwände.</summary>
public enum GridAxis { Columns, Rows }

/// <summary>Fehlendes Wandstück: hinter der Spalte bzw. Reihe Line, im Feld Cell der anderen Richtung. Beides ab 0 gezählt.</summary>
public sealed record MissingWall(GridAxis Axis, int Line, int Cell);

/// <summary>Platz für die Fächer. Bei einer variablen Richtung ist Target nur ein Richtwert für die Summe der Fächer, die Wände kommen dazu.</summary>
public readonly record struct GridFrame(double TargetWidth, double TargetDepth, bool VariableWidth, bool VariableDepth, double Thickness)
{
    public bool IsVariable(GridAxis axis) => axis == GridAxis.Columns ? VariableWidth : VariableDepth;
    public double Target(GridAxis axis) => axis == GridAxis.Columns ? TargetWidth : TargetDepth;
}

/// <summary>
/// Aufteilung eines Schubladen-Organizers in Spalten (von links gezählt) und Reihen (von hinten gezählt).
/// Ein Maß ist die lichte Weite in mm; null heißt „frei“: Solche Felder teilen sich gleichmäßig, was übrig bleibt.
/// Zwischen zwei Feldern kann die Wand stückweise fehlen. Unveränderlich, jede Änderung liefert eine neue Aufteilung.
/// </summary>
public sealed class DrawerLayout
{
    public const int MaxCells = 30;
    private static readonly CultureInfo German = CultureInfo.GetCultureInfo("de-AT");

    private readonly List<double?>[] _sizes;
    private readonly List<List<bool>>[] _walls; // je Richtung: Trennlinie, darin je Feld der anderen Richtung

    private DrawerLayout(List<double?>[] sizes, List<List<bool>>[] walls) => (_sizes, _walls) = (sizes, walls);

    public DrawerLayout(IEnumerable<double?> columns, IEnumerable<double?> rows, IEnumerable<MissingWall>? missing = null)
    {
        _sizes = new[] { columns.ToList(), rows.ToList() };
        if (_sizes.Any(s => s.Count is < 1 or > MaxCells)) throw new LayoutException($"Möglich sind 1 bis {MaxCells} Spalten und Reihen.");
        _walls = new[] { FullWalls(0), FullWalls(1) };
        foreach (MissingWall m in missing ?? Array.Empty<MissingWall>())
        {
            List<List<bool>> lines = _walls[(int)m.Axis];
            if (m.Line < 0 || m.Line >= lines.Count || m.Cell < 0 || m.Cell >= lines[m.Line].Count)
                throw new LayoutException("Ein fehlendes Wandstück liegt außerhalb der Aufteilung.");
            lines[m.Line][m.Cell] = false;
        }
    }

    /// <summary>Gleich große Fächer.</summary>
    public static DrawerLayout Equal(int columns, int rows) =>
        new(Enumerable.Repeat<double?>(null, Math.Clamp(columns, 1, MaxCells)), Enumerable.Repeat<double?>(null, Math.Clamp(rows, 1, MaxCells)));

    public IReadOnlyList<double?> Columns => _sizes[0];
    public IReadOnlyList<double?> Rows => _sizes[1];
    public IReadOnlyList<double?> Sizes(GridAxis axis) => _sizes[(int)axis];
    public int Count(GridAxis axis) => _sizes[(int)axis].Count;

    /// <summary>Steht hinter Feld line eine Wand, und zwar im Feld cell der anderen Richtung? Außerhalb gibt es keine.</summary>
    public bool HasWall(GridAxis axis, int line, int cell)
    {
        List<List<bool>> lines = _walls[(int)axis];
        return line >= 0 && line < lines.Count && cell >= 0 && cell < lines[line].Count && lines[line][cell];
    }

    public IEnumerable<MissingWall> Missing =>
        from axis in new[] { GridAxis.Columns, GridAxis.Rows }
        from line in Enumerable.Range(0, Count(axis) - 1)
        from cell in Enumerable.Range(0, Count(Other(axis)))
        where !HasWall(axis, line, cell)
        select new MissingWall(axis, line, cell);

    /// <summary>Lichte Weiten aller Felder in mm. Reicht der Platz nicht, sind freie Felder zu klein oder negativ (siehe Validate).</summary>
    public double[] Resolve(GridAxis axis, GridFrame frame)
    {
        List<double?> sizes = _sizes[(int)axis];
        double used = sizes.Sum(s => s ?? 0) + (frame.IsVariable(axis) ? 0 : (sizes.Count - 1) * frame.Thickness);
        int free = sizes.Count(s => s == null);
        double share = free == 0 ? 0 : (frame.Target(axis) - used) / free;
        return sizes.Select(s => s ?? share).ToArray();
    }

    /// <summary>Innenmaß der ganzen Kiste in dieser Richtung.</summary>
    public double InnerSize(GridAxis axis, GridFrame frame) => frame.IsVariable(axis)
        ? Resolve(axis, frame).Sum() + (Count(axis) - 1) * frame.Thickness
        : frame.Target(axis);

    /// <summary>Anfang und Ende jedes Feldes, gemessen von links bzw. von hinten.</summary>
    public (double From, double To)[] Spans(GridAxis axis, GridFrame frame)
    {
        double[] sizes = Resolve(axis, frame);
        var result = new (double, double)[sizes.Length];
        double at = 0;
        for (int i = 0; i < sizes.Length; i++)
        {
            result[i] = (at, at + sizes[i]);
            at += sizes[i] + frame.Thickness;
        }
        return result;
    }

    /// <summary>Kleinste lichte Weite eines Feldes, darunter hätten Zinken und Schlitze keinen Platz mehr.</summary>
    public static double MinSize(double thickness) => Math.Max(5, 2 * thickness);

    public string? Validate(GridFrame frame)
    {
        double min = MinSize(frame.Thickness);
        foreach (GridAxis axis in new[] { GridAxis.Columns, GridAxis.Rows })
        {
            var (name, side) = axis == GridAxis.Columns ? ("Spalten", "Breite") : ("Reihen", "Tiefe");
            List<double?> sizes = _sizes[(int)axis];
            if (sizes.Any(s => s is double v && (!double.IsFinite(v) || v < min || v > 5000)))
                return $"Jede der {name} braucht mindestens {N(min)} mm lichte Weite.";
            double needed = sizes.Sum(s => s ?? min) + (frame.IsVariable(axis) ? 0 : (sizes.Count - 1) * frame.Thickness), space = frame.Target(axis);
            bool rest = sizes.Contains(null);
            if (rest && needed > space + 0.005)
                return frame.IsVariable(axis)
                    ? $"Der Richtwert für die {side} ist zu klein: Die {name} brauchen mindestens {N(needed)} mm, vorgesehen sind {N(space)} mm."
                    : $"Die {name} brauchen samt Wänden mindestens {N(needed)} mm, innen sind nur {N(space)} mm Platz. Vergrößere die {side} oder stell sie auf „variabel“.";
            if (!rest && !frame.IsVariable(axis) && Math.Abs(needed - space) > 0.05)
                return $"Die {name} ergeben samt Wänden {N(needed)} mm, innen sind es aber {N(space)} mm. Mach eines der Maße frei, ändere die {side} oder stell sie auf „variabel“.";
        }
        return null;
    }

    // ---- Änderungen; Felder zählen hier ab 0 ----

    /// <summary>
    /// Teilt ein Feld. Es entstehen Felder mit den Maßen sizes, von vorne (links bzw. hinten) oder mit fromEnd vom anderen Ende weg, und ein
    /// Rest, falls etwas übrig bleibt. cells: nur in diesen Feldern der anderen Richtung stehen die neuen Wände, null heißt überall.
    /// </summary>
    public DrawerLayout Split(GridAxis axis, int index, IReadOnlyList<double> sizes, bool fromEnd, IReadOnlyCollection<int>? cells, GridFrame frame)
    {
        CheckIndex(axis, index);
        CheckCells(Other(axis), cells);
        double t = frame.Thickness, min = MinSize(t), whole = Resolve(axis, frame)[index], sum = sizes.Sum();
        if (sizes.Count == 0 || sizes.Any(s => !double.IsFinite(s) || s < min))
            throw new LayoutException($"Ein Fach muss mindestens {N(min)} mm lichte Weite haben.");

        DrawerLayout result = FreezeOthers(axis, index, frame);
        bool free = _sizes[(int)axis][index] == null;
        double rest = whole - sum - (free && frame.IsVariable(axis) ? 0 : sizes.Count * t);
        var parts = sizes.Select(s => (double?)s).ToList();
        if (rest >= min - 1e-6) parts.Add(free ? null : rest);
        else if (!(free && frame.IsVariable(axis))) // bei variabler Größe wächst die Kiste einfach mit
        {
            double exact = whole - sum - (sizes.Count - 1) * t; // geht es ohne Rest genau auf?
            if (Math.Abs(exact) > 0.05)
                throw new LayoutException(exact < 0
                    ? $"Dafür sind samt Wänden {N(whole - exact)} mm nötig, dort sind aber nur {N(whole)} mm frei."
                    : $"Es blieben nur {N(Math.Max(0, rest))} mm übrig, das ist zu schmal für ein eigenes Fach. Gib andere Maße an oder stell {(axis == GridAxis.Columns ? "die Breite" : "die Tiefe")} auf „variabel“.");
            if (free) parts[^1] = null; // der letzte Teil nimmt winzige Rundungsreste auf
        }
        if (fromEnd) parts.Reverse();
        result.Replace(axis, index, parts, cells);
        return result;
    }

    /// <summary>Teilt ein Feld in count gleich große.</summary>
    public DrawerLayout SplitEqually(GridAxis axis, int index, int count, IReadOnlyCollection<int>? cells, GridFrame frame)
    {
        CheckIndex(axis, index);
        CheckCells(Other(axis), cells);
        if (count < 2) throw new LayoutException("Zum Teilen sind mindestens zwei Fächer nötig.");
        DrawerLayout result = FreezeOthers(axis, index, frame);
        double? size = _sizes[(int)axis][index];
        double? each = size == null ? null : (size - (count - 1) * frame.Thickness) / count;
        result.Replace(axis, index, Enumerable.Repeat(each, count).ToList(), cells);
        return result;
    }

    /// <summary>Setzt eine Wand mit distance mm lichtem Abstand zur Außenwand. Steht dort schon eine, wird sie ergänzt.</summary>
    public DrawerLayout AddWall(GridAxis axis, double distance, bool fromEnd, IReadOnlyCollection<int>? cells, GridFrame frame)
    {
        CheckCells(Other(axis), cells);
        double t = frame.Thickness, inner = InnerSize(axis, frame), start = fromEnd ? inner - distance - t : distance;
        if (!double.IsFinite(distance) || distance <= 0) throw new LayoutException("Der Abstand muss größer als 0 sein.");
        var spans = Spans(axis, frame);
        for (int i = 0; i < spans.Length - 1; i++)
            if (Math.Abs(spans[i].To - start) < 0.05) return SetWall(axis, i, cells, true);

        for (int i = 0; i < spans.Length; i++)
        {
            var (from, to) = spans[i];
            if (start < from - 1e-6 || start + t > to + 1e-6) continue;
            double part = fromEnd ? to - start - t : start - from;
            double other = to - from - t - part;
            if (Math.Min(part, other) < MinSize(t) - 1e-6)
                throw new LayoutException($"Dort ist schon eine Wand zu nahe, dazwischen blieben nur {N(Math.Max(0, Math.Min(part, other)))} mm.");
            return Split(axis, i, new[] { part }, fromEnd, cells, frame);
        }
        throw new LayoutException(distance + t > inner
            ? $"So weit reicht die Kiste nicht, innen sind es {N(inner)} mm."
            : $"Bei {N(distance)} mm steht schon eine andere Wand im Weg.");
    }

    /// <summary>Entfernt oder ergänzt die Wand hinter Feld line.</summary>
    public DrawerLayout SetWall(GridAxis axis, int line, IReadOnlyCollection<int>? cells, bool present)
    {
        if (line < 0 || line >= Count(axis) - 1)
            throw new LayoutException(axis == GridAxis.Columns ? "Zwischen diesen Spalten gibt es keine Wand." : "Zwischen diesen Reihen gibt es keine Wand.");
        CheckCells(Other(axis), cells);
        DrawerLayout result = Copy();
        List<bool> wall = result._walls[(int)axis][line];
        for (int i = 0; i < wall.Count; i++)
            if (cells == null || cells.Contains(i)) wall[i] = present;
        return result;
    }

    /// <summary>
    /// Macht aus zwei Feldern eines, wenn zwischen ihnen nirgends mehr eine Wand steht und beide gleich aufgeteilt sind.
    /// Alle übrigen Wände bleiben, wo sie sind.
    /// </summary>
    public DrawerLayout Simplify(GridFrame frame)
    {
        DrawerLayout result = this;
        foreach (GridAxis axis in new[] { GridAxis.Columns, GridAxis.Rows })
            for (int line = result.Count(axis) - 2; line >= 0; line--)
            {
                if (result._walls[(int)axis][line].Contains(true) || result._walls[1 - (int)axis].Any(w => w[line] != w[line + 1])) continue;
                double[] now = result.Resolve(axis, frame);
                result = result.Copy();
                List<double?> sizes = result._sizes[(int)axis];
                bool free = sizes[line] == null || sizes[line + 1] == null;
                bool othersFree = Enumerable.Range(0, sizes.Count).Any(i => i != line && i != line + 1 && sizes[i] == null);
                if (free && othersFree && frame.IsVariable(axis))
                    for (int i = 0; i < sizes.Count; i++) sizes[i] ??= now[i];
                sizes[line] = free && !othersFree ? null : now[line] + frame.Thickness + now[line + 1];
                sizes.RemoveAt(line + 1);
                result._walls[(int)axis].RemoveAt(line);
                foreach (List<bool> w in result._walls[1 - (int)axis]) w.RemoveAt(line + 1);
            }
        return result;
    }

    /// <summary>Ändert das Maß eines Feldes, null macht es frei. Bei fester Größe gibt dann ein anderes Feld nach.</summary>
    public DrawerLayout Resize(GridAxis axis, int index, double? size, GridFrame frame)
    {
        CheckIndex(axis, index);
        DrawerLayout result = Copy();
        List<double?> sizes = result._sizes[(int)axis];
        sizes[index] = size;
        if (!frame.IsVariable(axis) && !sizes.Contains(null))
        {
            if (sizes.Count == 1) throw new LayoutException("Es gibt nur ein Fach, sein Maß ergibt sich aus der Größe der Kiste.");
            sizes[index == sizes.Count - 1 ? sizes.Count - 2 : sizes.Count - 1] = null;
        }
        return result;
    }

    /// <summary>Lässt ein Feld am Rand samt seiner Wand weg; die Kiste wird entsprechend kleiner. Nur bei variabler Größe möglich.</summary>
    public DrawerLayout RemoveEdgeCell(GridAxis axis, int index, GridFrame frame)
    {
        CheckIndex(axis, index);
        if (!frame.IsVariable(axis)) throw new LayoutException("Bei einem fixen Maß bleibt die Größe gleich. Stell es dafür auf „variabel“.");
        if (Count(axis) < 2 || (index != 0 && index != Count(axis) - 1)) throw new LayoutException("Weglassen lässt sich nur ein Feld am Rand.");
        DrawerLayout result = FreezeOthers(axis, index, frame);
        result._sizes[(int)axis].RemoveAt(index);
        result._walls[(int)axis].RemoveAt(index == 0 ? 0 : index - 1);
        foreach (List<bool> w in result._walls[1 - (int)axis]) w.RemoveAt(index);
        return result;
    }

    /// <summary>Übernimmt eingetippte Maße. Bleibt die Zahl der Felder gleich, bleiben auch die entfernten Wände.</summary>
    public DrawerLayout WithSizes(GridAxis axis, IReadOnlyList<double?> sizes)
    {
        IReadOnlyList<double?> columns = axis == GridAxis.Columns ? sizes : Columns, rows = axis == GridAxis.Rows ? sizes : Rows;
        return new DrawerLayout(columns, rows, sizes.Count == Count(axis) ? Missing.ToList() : null);
    }

    /// <summary>Maße als Text, zum Beispiel „60; 60; *“. Ein Stern steht für ein freies Feld.</summary>
    public string SizesText(GridAxis axis) => string.Join("; ", Sizes(axis).Select(v => v is double d ? N(d) : "*"));

    /// <summary>Liest eine Liste von Maßen. Erlaubt sind auch Kurzformen wie „4x60; *“.</summary>
    public static List<double?> ParseSizes(string text)
    {
        var result = new List<double?>();
        foreach (string word in text.Split(new[] { ';', ' ', '\t', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries))
        {
            string[] parts = word.ToLowerInvariant().Replace("mm", "").Replace('×', 'x').Split('x');
            string size = parts[^1];
            int count = 1;
            if (parts.Length > 2 || (parts.Length == 2 && (!int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out count) || count is < 1 or > MaxCells)))
                throw new LayoutException($"„{word}“ ist keine gültige Angabe.");
            if (size.Length == 0) continue; // allein stehendes „mm“
            double? value = null;
            if (size is not ("*" or "frei"))
            {
                if (!double.TryParse(size.Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double number))
                    throw new LayoutException($"„{word}“ ist keine gültige Angabe. Beispiel: 60; 60; *");
                value = number;
            }
            result.AddRange(Enumerable.Repeat(value, count));
        }
        if (result.Count is 0 or > MaxCells) throw new LayoutException($"Möglich sind 1 bis {MaxCells} Maße, getrennt durch Strichpunkte.");
        return result;
    }

    /// <summary>Zahl der Fächer; Felder ohne Wand dazwischen zählen als eines.</summary>
    public int Compartments()
    {
        int columns = Count(GridAxis.Columns), rows = Count(GridAxis.Rows), result = 0;
        var seen = new bool[columns, rows];
        for (int c = 0; c < columns; c++)
            for (int r = 0; r < rows; r++)
            {
                if (seen[c, r]) continue;
                result++;
                var open = new Stack<(int C, int R)>();
                void Visit(int x, int y)
                {
                    if (seen[x, y]) return;
                    seen[x, y] = true;
                    open.Push((x, y));
                }
                Visit(c, r);
                while (open.Count > 0)
                {
                    var (x, y) = open.Pop();
                    if (x + 1 < columns && !HasWall(GridAxis.Columns, x, y)) Visit(x + 1, y);
                    if (x > 0 && !HasWall(GridAxis.Columns, x - 1, y)) Visit(x - 1, y);
                    if (y + 1 < rows && !HasWall(GridAxis.Rows, y, x)) Visit(x, y + 1);
                    if (y > 0 && !HasWall(GridAxis.Rows, y - 1, x)) Visit(x, y - 1);
                }
            }
        return result;
    }

    private static GridAxis Other(GridAxis axis) => (GridAxis)(1 - (int)axis);

    private List<List<bool>> FullWalls(int axis) =>
        Enumerable.Range(0, _sizes[axis].Count - 1).Select(_ => Enumerable.Repeat(true, _sizes[1 - axis].Count).ToList()).ToList();

    private DrawerLayout Copy() => new(_sizes.Select(s => s.ToList()).ToArray(), _walls.Select(a => a.Select(l => l.ToList()).ToList()).ToArray());

    /// <summary>Andere freie Felder behalten ihr jetziges Maß, wenn sie beim Teilen sonst mitwandern würden.</summary>
    private DrawerLayout FreezeOthers(GridAxis axis, int index, GridFrame frame)
    {
        DrawerLayout result = Copy();
        if (_sizes[(int)axis][index] != null && !frame.IsVariable(axis)) return result; // die neuen Wände gehen vom geteilten Feld ab
        double[] now = Resolve(axis, frame);
        List<double?> sizes = result._sizes[(int)axis];
        for (int i = 0; i < sizes.Count; i++)
            if (i != index) sizes[i] ??= now[i];
        return result;
    }

    /// <summary>Ersetzt ein Feld durch mehrere. Wände der anderen Richtung laufen durch alle neuen Felder weiter.</summary>
    private void Replace(GridAxis axis, int index, List<double?> parts, IReadOnlyCollection<int>? cells)
    {
        int a = (int)axis, added = parts.Count - 1;
        if (_sizes[a].Count + added > MaxCells) throw new LayoutException($"Mehr als {MaxCells} Spalten oder Reihen sind nicht möglich.");
        _sizes[a].RemoveAt(index);
        _sizes[a].InsertRange(index, parts);
        int across = _sizes[1 - a].Count;
        for (int i = 0; i < added; i++)
            _walls[a].Insert(index, Enumerable.Range(0, across).Select(c => cells == null || cells.Contains(c)).ToList());
        foreach (List<bool> wall in _walls[1 - a]) wall.InsertRange(index, Enumerable.Repeat(wall[index], added));
    }

    private void CheckIndex(GridAxis axis, int index)
    {
        if (index < 0 || index >= Count(axis))
            throw new LayoutException(axis == GridAxis.Columns ? $"Es gibt nur {Count(axis)} Spalte(n)." : $"Es gibt nur {Count(axis)} Reihe(n).");
    }

    private void CheckCells(GridAxis axis, IReadOnlyCollection<int>? cells)
    {
        if (cells == null) return;
        if (cells.Count == 0) throw new LayoutException("Es ist nicht angegeben, wo die Wand stehen soll.");
        foreach (int c in cells) CheckIndex(axis, c);
    }

    private static string N(double v) => v.ToString("0.##", German);
}
