using System.Collections.Generic;

namespace BullBox.Core;

public enum BoxType { Closed, Slanted, Pegboard }

public static class BoxTypes
{
    public static string Title(this BoxType type) => type switch
    {
        BoxType.Slanted => "Kiste mit Schräge",
        BoxType.Pegboard => "SKÅDIS Lochplatte",
        _ => "Geschlossene Kiste",
    };

    public static List<Part> Build(BoxSettings s) => s.Type switch
    {
        BoxType.Slanted => SlantedBox.Build(s),
        BoxType.Pegboard => Pegboard.Build(s),
        _ => ClosedBox.Build(s),
    };
}
