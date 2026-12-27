using System;

namespace BullBox.Assistant;

/// <summary>Fehler mit einer Meldung, die der Benutzer direkt versteht.</summary>
public sealed class AssistantException : Exception
{
    public AssistantException(string message) : base(message) { }
}
