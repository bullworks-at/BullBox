using System;
using System.Runtime.InteropServices;

namespace BullBox.Views;

/// <summary>Öffnet die Spracheingabe von Windows (Windows+H). Sie schreibt in das Feld, das gerade den Cursor hat.</summary>
public static class Dictation
{
    private const ushort WindowsKey = 0x5B, HKey = 0x48;
    private const uint Extended = 1, KeyUp = 2;

    /// <summary>Liefert false, wenn Windows den Tastendruck nicht angenommen hat.</summary>
    public static bool Toggle()
    {
        var keys = new[]
        {
            Key(WindowsKey, Extended), Key(HKey, 0),
            Key(HKey, KeyUp), Key(WindowsKey, Extended | KeyUp),
        };
        return SendInput((uint)keys.Length, keys, Marshal.SizeOf<Input>()) == keys.Length;
    }

    private static Input Key(ushort key, uint flags) => new() { Type = 1, VirtualKey = key, Flags = flags };

    // Aufbau von INPUT mit KEYBDINPUT unter 64 Bit; BullBox wird nur für x64 gebaut
    [StructLayout(LayoutKind.Explicit, Size = 40)]
    private struct Input
    {
        [FieldOffset(0)] public uint Type;
        [FieldOffset(8)] public ushort VirtualKey;
        [FieldOffset(10)] public ushort ScanCode;
        [FieldOffset(12)] public uint Flags;
        [FieldOffset(16)] public uint Time;
        [FieldOffset(24)] public UIntPtr ExtraInfo;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint count, Input[] inputs, int size);
}
