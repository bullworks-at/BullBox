using System;
using System.Collections.Generic;
using System.Linq;

namespace BullBox.Core;

/// <summary>Wie sich zwei Zwischenwände treffen.</summary>
public enum WallJoint
{
    None,
    /// <summary>Beide sind zur Hälfte geschlitzt: Kreuzung.</summary>
    Halved,
    /// <summary>Die Längswand endet und steckt mit Zinken in der Querwand.</summary>
    LengthwiseEnds,
    /// <summary>Die Querwand endet und steckt mit Zinken in der Längswand.</summary>
    CrosswiseEnds,
}

/// <summary>
/// Verbindungen der Zwischenwände untereinander. Kreuzungen steckt man von oben zusammen, Zinken seitlich. Beides gemischt kann sich
/// gegenseitig sperren; solche Verbindungen werden dann ebenfalls halb geschlitzt, denn damit geht es immer.
/// </summary>
public sealed class DrawerJoints
{
    /// <summary>Durchgehendes Stück einer Zwischenwand von Feld First bis Last der anderen Richtung.</summary>
    public sealed record Wall(GridAxis Axis, int Line, int First, int Last);

    /// <summary>Wand A darf sich nicht ohne B in Richtung Direction (0 rechts, 1 vorne, 2 oben) bewegen.</summary>
    private readonly record struct Bond(int A, int B, int Direction);

    private readonly DrawerLayout _layout;
    private readonly HashSet<(int Column, int Row)> _halved = new();

    public DrawerJoints(DrawerLayout layout, GridFrame frame)
    {
        _layout = layout;
        Walls = new[] { GridAxis.Columns, GridAxis.Rows }.SelectMany(FindWalls).ToList();
        List<Bond> collisions = Collisions(frame);
        while (Crossings().Any(c => At(c.Column, c.Row) is WallJoint.LengthwiseEnds or WallJoint.CrosswiseEnds))
        {
            HashSet<int>? locked = Locked(Enumerable.Range(0, Walls.Count).ToHashSet(), JointBonds().Concat(collisions).ToList());
            if (locked == null) break;
            var change = Crossings().Where(c => At(c.Column, c.Row) is WallJoint.LengthwiseEnds or WallJoint.CrosswiseEnds
                && locked.Contains(WallIndex(GridAxis.Columns, c.Column, c.Row)) && locked.Contains(WallIndex(GridAxis.Rows, c.Row, c.Column))).ToList();
            if (change.Count == 0) break;
            _halved.UnionWith(change);
        }
    }

    public IReadOnlyList<Wall> Walls { get; }

    /// <summary>Verbindung hinter Spalte column und hinter Reihe row.</summary>
    public WallJoint At(int column, int row)
    {
        bool behind = _layout.HasWall(GridAxis.Columns, column, row), before = _layout.HasWall(GridAxis.Columns, column, row + 1);
        bool left = _layout.HasWall(GridAxis.Rows, row, column), right = _layout.HasWall(GridAxis.Rows, row, column + 1);
        if (!(behind || before) || !(left || right)) return WallJoint.None;
        if ((behind && before && left && right) || _halved.Contains((column, row))) return WallJoint.Halved;
        return behind && before ? WallJoint.CrosswiseEnds : WallJoint.LengthwiseEnds;
    }

    public WallJoint At(GridAxis axis, int line, int across) => axis == GridAxis.Columns ? At(line, across) : At(across, line);

    private IEnumerable<(int Column, int Row)> Crossings() =>
        from column in Enumerable.Range(0, _layout.Count(GridAxis.Columns) - 1)
        from row in Enumerable.Range(0, _layout.Count(GridAxis.Rows) - 1)
        where At(column, row) != WallJoint.None
        select (column, row);

    private IEnumerable<Wall> FindWalls(GridAxis axis)
    {
        int cells = _layout.Count(axis == GridAxis.Columns ? GridAxis.Rows : GridAxis.Columns);
        for (int line = 0; line < _layout.Count(axis) - 1; line++)
            for (int i = 0; i < cells; i++)
            {
                if (!_layout.HasWall(axis, line, i)) continue;
                int first = i;
                while (_layout.HasWall(axis, line, i + 1)) i++;
                yield return new Wall(axis, line, first, i);
            }
    }

    /// <summary>Wand, die hinter Feld across der anderen Richtung ankommt oder weiterläuft.</summary>
    private int WallIndex(GridAxis axis, int line, int across)
    {
        for (int i = 0; i < Walls.Count; i++)
            if (Walls[i].Axis == axis && Walls[i].Line == line && Walls[i].First <= across + 1 && Walls[i].Last >= across) return i;
        return -1;
    }

    // ---- Lässt es sich zusammenstecken? ----

    private List<Bond> JointBonds()
    {
        var bonds = new List<Bond>();
        foreach (var (column, row) in Crossings())
        {
            int lengthwise = WallIndex(GridAxis.Columns, column, row), crosswise = WallIndex(GridAxis.Rows, row, column);
            void Together(int direction)
            {
                bonds.Add(new Bond(lengthwise, crosswise, direction));
                bonds.Add(new Bond(crosswise, lengthwise, direction));
            }
            WallJoint joint = At(column, row);
            if (joint == WallJoint.Halved)
            {
                // Die Querwand sitzt von oben auf der Längswand
                Together(0);
                Together(1);
                bonds.Add(new Bond(lengthwise, crosswise, 2));
                continue;
            }
            Together(2);
            // Die endende Wand lässt sich von der anderen weg herausziehen; das regeln schon die Zusammenstöße. An einer Ecke ist auch
            // die andere Richtung frei.
            bool corner = _layout.HasWall(GridAxis.Columns, column, row) != _layout.HasWall(GridAxis.Columns, column, row + 1)
                       && _layout.HasWall(GridAxis.Rows, row, column) != _layout.HasWall(GridAxis.Rows, row, column + 1);
            if (!corner)
            {
                Together(joint == WallJoint.LengthwiseEnds ? 0 : 1);
                continue;
            }
            // Querwand links davon, Längswand dahinter
            bool left = _layout.HasWall(GridAxis.Rows, row, column), behind = _layout.HasWall(GridAxis.Columns, column, row);
            bonds.Add(left ? new Bond(crosswise, lengthwise, 0) : new Bond(lengthwise, crosswise, 0));
            bonds.Add(behind ? new Bond(lengthwise, crosswise, 1) : new Bond(crosswise, lengthwise, 1));
        }
        return bonds;
    }

    /// <summary>Wer sich nach rechts oder vorne bewegt, schiebt alles vor sich her, was ihm im Weg steht.</summary>
    private List<Bond> Collisions(GridFrame frame)
    {
        var columns = _layout.Spans(GridAxis.Columns, frame);
        var rows = _layout.Spans(GridAxis.Rows, frame);
        RectMm[] area = Walls.Select(w => w.Axis == GridAxis.Columns
            ? new RectMm(columns[w.Line].To, rows[w.First].From, columns[w.Line + 1].From, rows[w.Last].To)
            : new RectMm(columns[w.First].From, rows[w.Line].To, columns[w.Last].To, rows[w.Line + 1].From)).ToArray();
        const double near = 1e-6;
        var bonds = new List<Bond>();
        for (int a = 0; a < area.Length; a++)
            for (int b = 0; b < area.Length; b++)
            {
                RectMm p = area[a], q = area[b];
                if (q.X0 >= p.X1 - near && q.Y0 < p.Y1 - near && q.Y1 > p.Y0 + near) bonds.Add(new Bond(a, b, 0));
                if (q.Y0 >= p.Y1 - near && q.X0 < p.X1 - near && q.X1 > p.X0 + near) bonds.Add(new Bond(a, b, 1));
            }
        return bonds;
    }

    /// <summary>
    /// Nimmt die Wände gedanklich auseinander: Lässt sich eine Gruppe in eine Richtung wegbewegen, wird jeder Teil für sich weiter zerlegt.
    /// Liefert die Wände, die sich nicht mehr trennen lassen, sonst null.
    /// </summary>
    private static HashSet<int>? Locked(HashSet<int> all, List<Bond> bonds)
    {
        var groups = new Stack<HashSet<int>>();
        groups.Push(all);
        while (groups.Count > 0)
        {
            HashSet<int> group = groups.Pop();
            if (group.Count < 2) continue;
            HashSet<int>? moving = Enumerable.Range(0, 3).Select(d => Movable(group, bonds, d)).FirstOrDefault(m => m != null);
            if (moving == null) return group;
            groups.Push(moving);
            groups.Push(group.Where(i => !moving.Contains(i)).ToHashSet());
        }
        return null;
    }

    private static HashSet<int>? Movable(HashSet<int> group, List<Bond> bonds, int direction)
    {
        ILookup<int, int> follow = bonds.Where(b => b.Direction == direction && group.Contains(b.A) && group.Contains(b.B)).ToLookup(b => b.A, b => b.B);
        var stuck = new HashSet<int>(); // von hier aus bewegt sich immer alles
        foreach (int start in group)
        {
            var moving = new HashSet<int> { start };
            var open = new Stack<int>(moving);
            bool all = false;
            while (open.Count > 0 && !all)
                foreach (int next in follow[open.Pop()])
                {
                    if (stuck.Contains(next)) all = true;
                    if (moving.Add(next)) open.Push(next);
                }
            if (!all && moving.Count < group.Count) return moving;
            stuck.Add(start);
        }
        return null;
    }
}
