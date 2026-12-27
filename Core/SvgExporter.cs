using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace BullBox.Core;

/// <summary>Schreibt den Plan als SVG im Maßstab 1:1. Schrift wird als Kontur ausgegeben.</summary>
public static class SvgExporter
{
    public static string Export(Plan plan, Func<PlanLabel, IEnumerable<CutPath>> outlineText)
    {
        var sb = new StringBuilder();
        string w = N(plan.Width), h = N(plan.Height);
        sb.Append("<?xml version=\"1.0\" encoding=\"utf-8\"?>\n");
        sb.Append($"<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"{w}mm\" height=\"{h}mm\" viewBox=\"0 0 {w} {h}\">\n");
        sb.Append("  <title>BullBox – Geschlossene Kiste</title>\n");
        sb.Append("  <g id=\"Schnitt\" fill=\"none\" stroke=\"#000000\" stroke-width=\"0.1\">\n");
        foreach (CutPath cut in plan.Cuts)
            sb.Append($"    <path d=\"{PathData(cut)}\"/>\n");
        sb.Append("  </g>\n");
        sb.Append("  <g id=\"Beschriftung\" fill=\"#808080\" fill-rule=\"nonzero\" stroke=\"none\">\n");
        foreach (PlanLabel label in plan.Labels)
        {
            var parts = new List<string>();
            foreach (CutPath glyph in outlineText(label)) parts.Add(PathData(glyph));
            if (parts.Count > 0) sb.Append($"    <path d=\"{string.Join(" ", parts)}\"/>\n");
        }
        sb.Append("  </g>\n</svg>\n");
        return sb.ToString();
    }

    private static string PathData(CutPath path)
    {
        var sb = new StringBuilder();
        for (int i = 0; i < path.Points.Count; i++)
            sb.Append(i == 0 ? "M" : " L").Append(N(path.Points[i].X)).Append(' ').Append(N(path.Points[i].Y));
        if (path.Closed) sb.Append(" Z");
        return sb.ToString();
    }

    private static string N(double v) => v.ToString("0.####", CultureInfo.InvariantCulture);
}
