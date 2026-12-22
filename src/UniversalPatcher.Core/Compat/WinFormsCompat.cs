using System;
using UniversalPatcher;

// The original engine files use a handful of Windows Forms types that are not really UI:
// enums stored in settings files, the program folder, and yes/no questions. These are
// same-named, working equivalents so those files compile unmodified on every platform.
// Rule: a member is either implemented here or absent. Never add one that does nothing;
// leaving it out makes the compiler report the gap.
namespace System.Windows.Forms
{
    public static class Application
    {
        public static string StartupPath { get { return HostServices.DataRoot; } }
        public static string ExecutablePath { get { return Environment.ProcessPath; } }

        /// <summary>
        /// The original ran engine work on the UI thread and pumped messages here. Hosts of this library
        /// run engine work on a background thread, so all that is left to do is let other threads run.
        /// </summary>
        public static void DoEvents() { System.Threading.Thread.Yield(); }
    }

    public static class MessageBox
    {
        public static DialogResult Show(string text) { return Show(text, "", MessageBoxButtons.OK, MessageBoxIcon.None); }
        public static DialogResult Show(string text, string caption) { return Show(text, caption, MessageBoxButtons.OK, MessageBoxIcon.None); }
        public static DialogResult Show(string text, string caption, MessageBoxButtons buttons) { return Show(text, caption, buttons, MessageBoxIcon.None); }
        public static DialogResult Show(string text, string caption, MessageBoxButtons buttons, MessageBoxIcon icon)
        {
            return HostServices.Required(HostServices.Ask, nameof(HostServices.Ask))(new HostQuestion { Text = text, Title = caption, Buttons = buttons, Icon = icon });
        }
    }

    public static class Control
    {
        public static Keys ModifierKeys { get { return HostServices.Required(HostServices.ModifierKeys, nameof(HostServices.ModifierKeys))(); } }
    }

    public enum DialogResult { None = 0, OK = 1, Cancel = 2, Abort = 3, Retry = 4, Ignore = 5, Yes = 6, No = 7 }
    public enum MessageBoxButtons { OK = 0, OKCancel = 1, AbortRetryIgnore = 2, YesNoCancel = 3, YesNo = 4, RetryCancel = 5 }
    public enum MessageBoxIcon { None = 0, Hand = 16, Error = 16, Stop = 16, Question = 32, Exclamation = 48, Warning = 48, Asterisk = 64, Information = 64 }
    public enum FormWindowState { Normal = 0, Minimized = 1, Maximized = 2 }
    public enum SortOrder { None = 0, Ascending = 1, Descending = 2 }

    /// <summary>Same names and values as Windows Forms, so existing settings and keymap files load unchanged.</summary>
    [Flags]
    public enum Keys
    {
        None = 0, LButton = 1, RButton = 2, Cancel = 3, MButton = 4, XButton1 = 5, XButton2 = 6, Back = 8, Tab = 9, LineFeed = 10,
        Clear = 12, Enter = 13, Return = 13, ShiftKey = 16, ControlKey = 17, Menu = 18, Pause = 19, CapsLock = 20, Capital = 20,
        HangulMode = 21, HanguelMode = 21, KanaMode = 21, JunjaMode = 23, FinalMode = 24, KanjiMode = 25, HanjaMode = 25, Escape = 27,
        IMEConvert = 28, IMENonconvert = 29, IMEAccept = 30, IMEAceept = 30, IMEModeChange = 31, Space = 32, Prior = 33, PageUp = 33,
        PageDown = 34, Next = 34, End = 35, Home = 36, Left = 37, Up = 38, Right = 39, Down = 40, Select = 41, Print = 42, Execute = 43,
        Snapshot = 44, PrintScreen = 44, Insert = 45, Delete = 46, Help = 47, D0 = 48, D1 = 49, D2 = 50, D3 = 51, D4 = 52, D5 = 53,
        D6 = 54, D7 = 55, D8 = 56, D9 = 57, A = 65, B = 66, C = 67, D = 68, E = 69, F = 70, G = 71, H = 72, I = 73, J = 74, K = 75,
        L = 76, M = 77, N = 78, O = 79, P = 80, Q = 81, R = 82, S = 83, T = 84, U = 85, V = 86, W = 87, X = 88, Y = 89, Z = 90,
        LWin = 91, RWin = 92, Apps = 93, Sleep = 95, NumPad0 = 96, NumPad1 = 97, NumPad2 = 98, NumPad3 = 99, NumPad4 = 100,
        NumPad5 = 101, NumPad6 = 102, NumPad7 = 103, NumPad8 = 104, NumPad9 = 105, Multiply = 106, Add = 107, Separator = 108,
        Subtract = 109, Decimal = 110, Divide = 111, F1 = 112, F2 = 113, F3 = 114, F4 = 115, F5 = 116, F6 = 117, F7 = 118, F8 = 119,
        F9 = 120, F10 = 121, F11 = 122, F12 = 123, F13 = 124, F14 = 125, F15 = 126, F16 = 127, F17 = 128, F18 = 129, F19 = 130,
        F20 = 131, F21 = 132, F22 = 133, F23 = 134, F24 = 135, NumLock = 144, Scroll = 145, LShiftKey = 160, RShiftKey = 161,
        LControlKey = 162, RControlKey = 163, LMenu = 164, RMenu = 165, BrowserBack = 166, BrowserForward = 167, BrowserRefresh = 168,
        BrowserStop = 169, BrowserSearch = 170, BrowserFavorites = 171, BrowserHome = 172, VolumeMute = 173, VolumeDown = 174,
        VolumeUp = 175, MediaNextTrack = 176, MediaPreviousTrack = 177, MediaStop = 178, MediaPlayPause = 179, LaunchMail = 180,
        SelectMedia = 181, LaunchApplication1 = 182, LaunchApplication2 = 183, OemSemicolon = 186, Oem1 = 186, Oemplus = 187,
        Oemcomma = 188, OemMinus = 189, OemPeriod = 190, Oem2 = 191, OemQuestion = 191, Oem3 = 192, Oemtilde = 192, Oem4 = 219,
        OemOpenBrackets = 219, OemPipe = 220, Oem5 = 220, OemCloseBrackets = 221, Oem6 = 221, OemQuotes = 222, Oem7 = 222, Oem8 = 223,
        Oem102 = 226, OemBackslash = 226, ProcessKey = 229, Packet = 231, Attn = 246, Crsel = 247, Exsel = 248, EraseEof = 249,
        Play = 250, Zoom = 251, NoName = 252, Pa1 = 253, OemClear = 254, KeyCode = 65535, Shift = 65536, Control = 131072,
        Alt = 262144, Modifiers = -65536
    }
}

namespace System.Windows.Forms.DataVisualization.Charting
{
    /// <summary>Same names and values as Windows Forms charting: stored in the settings file.</summary>
    public enum ChartColorPalette
    {
        None = 0, Bright = 1, Grayscale = 2, Excel = 3, Light = 4, Pastel = 5, EarthTones = 6, SemiTransparent = 7,
        Berry = 8, Chocolate = 9, Fire = 10, SeaGreen = 11, BrightPastel = 12
    }
}

namespace System.Drawing
{
    public enum GraphicsUnit { World = 0, Display = 1, Pixel = 2, Point = 3, Inch = 4, Document = 5, Millimeter = 6 }

    [Flags]
    public enum FontStyle { Regular = 0, Bold = 1, Italic = 2, Underline = 4, Strikeout = 8 }

    /// <summary>Font description as stored in the settings file. Drawing with it is the host's job.</summary>
    public sealed class Font
    {
        public Font(string family, float size) : this(family, size, FontStyle.Regular, GraphicsUnit.Point) { }
        public Font(string family, float size, FontStyle style, GraphicsUnit unit)
        {
            FontFamily = new FontFamily(family);
            Size = size;
            Style = style;
            Unit = unit;
        }
        public FontFamily FontFamily { get; }
        public float Size { get; }
        public FontStyle Style { get; }
        public GraphicsUnit Unit { get; }
    }

    public sealed class FontFamily
    {
        public FontFamily(string name) { Name = name; }
        public string Name { get; }
    }
}
