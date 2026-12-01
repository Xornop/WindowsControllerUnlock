using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace ControllerUnlock
{
    /// <summary>Reads controllers the same way the credential provider does (XInput, OR of all pads).</summary>
    internal static class XInput
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct Gamepad { public ushort Buttons; public byte LT, RT; public short LX, LY, RX, RY; }

        [StructLayout(LayoutKind.Sequential)]
        private struct State { public uint Packet; public Gamepad Pad; }

        [DllImport("xinput1_4.dll", EntryPoint = "XInputGetState")]
        private static extern uint GetState14(uint index, out State state);

        [DllImport("xinput9_1_0.dll", EntryPoint = "XInputGetState")]
        private static extern uint GetState910(uint index, out State state);

        private static bool _useLegacy;

        /// <summary>Returns -1 if no controller is connected, otherwise the OR of pressed buttons.</summary>
        public static int Buttons()
        {
            int mask = -1;
            for (uint i = 0; i < 4; i++)
            {
                uint rc;
                State s;
                try
                {
                    rc = _useLegacy ? GetState910(i, out s) : GetState14(i, out s);
                }
                catch (DllNotFoundException) when (!_useLegacy)
                {
                    _useLegacy = true;
                    rc = GetState910(i, out s);
                }
                catch (Exception)
                {
                    return -1;
                }
                if (rc == 0)
                {
                    if (mask < 0) mask = 0;
                    mask |= s.Pad.Buttons;
                }
            }
            return mask;
        }

        private static readonly (int Bit, string Name)[] Names =
        {
            (0x1000, "A"), (0x2000, "B"), (0x4000, "X"), (0x8000, "Y"),
            (0x0001, "Up"), (0x0002, "Down"), (0x0004, "Left"), (0x0008, "Right"),
            (0x0100, "LB"), (0x0200, "RB"), (0x0040, "LS"), (0x0080, "RS"),
            (0x0010, "Start"), (0x0020, "Back"),
        };

        /// <summary>Readable name for a button mask, e.g. "A" or "LB+RB".</summary>
        public static string Describe(int mask)
        {
            var parts = new List<string>();
            foreach (var (bit, name) in Names)
                if ((mask & bit) != 0) parts.Add(name);
            return parts.Count > 0 ? string.Join("+", parts) : $"0x{mask:X}";
        }
    }
}
