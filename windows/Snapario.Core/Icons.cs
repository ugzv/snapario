using System.Collections.Concurrent;
using System.Globalization;
using SkiaSharp;

namespace Snapario.Core;

/// <summary>Everything Snapario has an icon for.</summary>
public enum Glyph
{
    Camera, Video, Area, Window, Screen, Page, Several, Again, Record, Stop, Play,
    Mark, Pencil, Arrow, Box, Highlighter, Wand, Cover, Number, Crop, Undo, Adjust, Palette, Eye, EyeOff,
    Person, Lock, Shelf, Copy, Picture, Stack, Apart, Compare, Combine, Swap, SwapUp, Sideways, Changes, Row, Column, Grid,
    Pin, Unpin, Select, Tidy, Trash, Sparkle, Folder, Notes, Open, Save, Download,
    Terminal, Code, Globe, Apps, Keyboard, Settings, Power, Close, Check, More,
    Plus, Enter, Back, Levels, Text, Star, Button, Bar, Card, Group, Dot,
    Learned,
}

/// <summary>
/// Snapario's icons: one set, one weight, for the shelf, the menus, the editor and the picker. Each is
/// drawn on a square of 16 points with a line of 1 point, as Windows 11's own are. When shown, its
/// straight lines are moved onto whole pixels and made whole pixels thick, so it is sharp at every display scale.
/// The bars of the picker and the editor have their own bolder ones, the same as on the Mac.
/// </summary>
public static class Icons
{
    // Parts are split by ";". "r x y w h c" is a rectangle with round corners, "o x y r" a circle,
    // "* x y r" a dot, "f path" a filled shape, "x path" a line that keeps clear of what it crosses,
    // and anything else a line, as SVG writes a path.
    // Lines go through the middle of a point (.5). What has one line down its middle is centred on 7.5.
    static readonly Dictionary<Glyph, string> Drawings = new()
    {
        // Taking
        [Glyph.Camera] = "M3.5 4.5 H4.9 L5.7 3.05 A1.1 1.1 0 0 1 6.65 2.5 H9.35 A1.1 1.1 0 0 1 10.3 3.05 L11.1 4.5 H12.5 A2 2 0 0 1 14.5 6.5 V11.5 A2 2 0 0 1 12.5 13.5 H3.5 A2 2 0 0 1 1.5 11.5 V6.5 A2 2 0 0 1 3.5 4.5 Z;o 8 9 2.5",
        [Glyph.Video] = "r 1.5 3.5 9 9 2;M10.5 6.9 L13.65 4.6 A0.53 0.53 0 0 1 14.5 5.03 V10.97 A0.53 0.53 0 0 1 13.65 11.4 L10.5 9.1",
        [Glyph.Area] = "M1.5 5.5 V4.5 A2 2 0 0 1 3.5 2.5 H4.5 M7 2.5 H9 M11.5 2.5 H12.5 A2 2 0 0 1 14.5 4.5 V5.5 M14.5 7.5 V8.5 M14.5 10.5 V11.5 A2 2 0 0 1 12.5 13.5 H11.5 M9 13.5 H7 M4.5 13.5 H3.5 A2 2 0 0 1 1.5 11.5 V10.5 M1.5 8.5 V7.5",
        [Glyph.Window] = "r 1.5 2.5 13 11 2;M1.5 5.5 H14.5",
        [Glyph.Screen] = "r 1.5 2.5 13 8 2;M6.5 10.5 V13.5 M9.5 10.5 V13.5 M4.5 13.5 H11.5",
        [Glyph.Page] = "M1.5 10.5 V4.5 A2 2 0 0 1 3.5 2.5 H11.5 A2 2 0 0 1 13.5 4.5 V10.5;M7.5 5.5 V14.5 M4.5 11.5 L7.5 14.5 L10.5 11.5",
        [Glyph.Several] = "r 5.5 1.5 9 9 2;M3.5 5.5 A2 2 0 0 0 1.5 7.5 V12.5 A2 2 0 0 0 3.5 14.5 H8.5 A2 2 0 0 0 10.5 12.5",
        [Glyph.Again] = "M13.17 6.1 A5.5 5.5 0 1 0 13.5 8;M13.5 2.5 V6.5 H9.5",
        [Glyph.Record] = "o 8 8 6.5;* 8 8 3",
        [Glyph.Stop] = "r 3.5 3.5 9 9 1.5",
        [Glyph.Play] = "f M4 3.2 A1 1 0 0 1 5.54 2.36 L13.0 7.16 A1 1 0 0 1 13.0 8.84 L5.54 13.64 A1 1 0 0 1 4 12.8 Z",

        // Marking
        [Glyph.Mark] = "M8.5 2.5 H4.5 A2 2 0 0 0 2.5 4.5 V11.5 A2 2 0 0 0 4.5 13.5 H11.5 A2 2 0 0 0 13.5 11.5 V7.5;f M6 10.4 A0.4 0.4 0 0 1 5.6 9.9 L6.2 7.5 L12 1.7 A1.63 1.63 0 0 1 14.3 4 L8.5 9.8 Z",
        [Glyph.Pencil] = "M10.3 3.3 L11.3 2.3 A1.7 1.7 0 0 1 13.7 4.7 L5.3 13.1 L2.4 13.6 L2.9 10.7 Z M9.5 4.1 L11.9 6.5",
        [Glyph.Arrow] = "M3.5 12.5 L12.5 3.5 M6.5 3.5 H12.5 V9.5",
        [Glyph.Box] = "r 1.5 3.5 13 9 2",
        [Glyph.Highlighter] = "M3.5 1.5 V5.5 A2 2 0 0 0 5.5 7.5 H9.5 A2 2 0 0 0 11.5 5.5 V1.5 M5.5 7.5 V12.2 L9.5 10.3 V7.5 M2.5 14.5 H12.5",
        [Glyph.Wand] = "f M1.6 12.4 L8.5 5.5 L10.5 7.5 L3.6 14.4 A1.41 1.41 0 0 1 1.6 12.4 Z;M12.5 1.5 V4.5 M11 3 H14 M4.5 2.5 V5.5 M3 4 H6 M13.5 9.5 V12.5 M12 11 H15",
        [Glyph.Cover] = "r 2.5 2.5 11 11 1;M6.5 2.5 V13.5 M9.5 2.5 V13.5 M2.5 6.5 H13.5 M2.5 9.5 H13.5",
        [Glyph.Number] = "M6.5 2.5 L4.5 13.5 M11.5 2.5 L9.5 13.5 M3 5.5 H13.5 M2.5 10.5 H13",
        [Glyph.Crop] = "M4.5 1.5 V9.5 A2 2 0 0 0 6.5 11.5 H14.5 M1.5 4.5 H9.5 A2 2 0 0 1 11.5 6.5 V14.5",
        [Glyph.Undo] = "M5.5 2.5 L2.5 5.5 L5.5 8.5 M2.5 5.5 H9.5 A4 4 0 0 1 9.5 13.5 H6.5",
        [Glyph.Adjust] = "M1.5 4.5 H8.5 M12.5 4.5 H14.5 M1.5 11.5 H3.5 M7.5 11.5 H14.5;o 10.5 4.5 2;o 5.5 11.5 2",
        [Glyph.Palette] = "M8 1.5 A6.5 6.5 0 1 0 8 14.5 C9.5 14.5 9.9 13.4 9.4 12.3 C8.8 11 9.8 9.9 11.1 9.9 H12.6 C13.8 9.9 14.5 9.1 14.5 8 A6.5 6.5 0 0 0 8 1.5 Z;* 4.6 8.4 0.8;* 6 5.2 0.8;* 9.4 4.6 0.8;* 11.8 7 0.8",

        // Hiding
        [Glyph.Eye] = "M1.5 9.5 C2.4 6.5 5 4.5 8 4.5 C11 4.5 13.6 6.5 14.5 9.5;o 8 10 2.5",
        [Glyph.EyeOff] = "M1.5 8.5 C2.4 5.5 5 3.5 8 3.5 C11 3.5 13.6 5.5 14.5 8.5;o 8 9 2.5;x M2.5 3.5 L12.5 13.5",
        [Glyph.Person] = "o 8 5 2.5;M4.5 9.5 H11.5 A1 1 0 0 1 12.5 10.5 C12.5 12.6 10.7 13.5 8 13.5 C5.3 13.5 3.5 12.6 3.5 10.5 A1 1 0 0 1 4.5 9.5 Z",
        [Glyph.Lock] = "r 3.5 6.5 9 7 2;M5.5 6.5 V4.5 A2.5 2.5 0 0 1 10.5 4.5 V6.5;* 8 10 1",

        // The shelf and its pictures
        [Glyph.Shelf] = "r 2.5 3.5 5 7 1;r 9.5 6.5 4 4 1;M1.5 13.5 H14.5",
        [Glyph.Copy] = "r 5.5 1.5 8 10 2;M3.6 4.1 A2 2 0 0 0 2.5 5.9 V11.5 A3 3 0 0 0 5.5 14.5 H9.6 A2 2 0 0 0 11.4 13.4",
        [Glyph.Picture] = "r 2.5 2.5 11 11 2;M3.2 12.8 L7 9.2 A1.45 1.45 0 0 1 9 9.2 L12.8 12.8;* 10.5 5.5 1",
        [Glyph.Stack] = "M7.5 1.7 L13.6 4.9 L7.5 8.1 L1.4 4.9 Z M1.6 8 L7.5 11.1 L13.4 8 M1.6 11.1 L7.5 14.2 L13.4 11.1",
        [Glyph.Apart] = "r 1.5 1.5 6 6 1.5;r 8.5 8.5 6 6 1.5",
        [Glyph.Compare] = "M7.5 1.5 V14.5 M5.5 3.5 H3.5 A2 2 0 0 0 1.5 5.5 V10.5 A2 2 0 0 0 3.5 12.5 H5.5 M9.5 3.5 H11.5 A2 2 0 0 1 13.5 5.5 V10.5 A2 2 0 0 1 11.5 12.5 H9.5",
        [Glyph.Combine] = "r 2.5 2.5 11 11 2;M7.5 2.5 V13.5 M7.5 7.5 H13.5",
        [Glyph.Swap] = "M2.5 4.5 H13.5 M11.5 2.5 L13.5 4.5 L11.5 6.5 M13.5 11.5 H2.5 M4.5 9.5 L2.5 11.5 L4.5 13.5",
        [Glyph.SwapUp] = "M4.5 2.5 V13.5 M2.5 11.5 L4.5 13.5 L6.5 11.5 M11.5 13.5 V2.5 M9.5 4.5 L11.5 2.5 L13.5 4.5",
        [Glyph.Changes] = "r 1.5 1.5 9 9 2;r 5.5 5.5 9 9 2",
        [Glyph.Row] = "r 1.5 2.5 5 11 1.5;r 9.5 2.5 5 11 1.5",
        [Glyph.Column] = "r 2.5 1.5 11 5 1.5;r 2.5 9.5 11 5 1.5",
        [Glyph.Grid] = "r 1.5 1.5 5 5 1;r 9.5 1.5 5 5 1;r 1.5 9.5 5 5 1;r 9.5 9.5 5 5 1",
        [Glyph.Sideways] = "M1.5 7.5 H14.5 M4.5 4.5 L1.5 7.5 L4.5 10.5 M11.5 4.5 L14.5 7.5 L11.5 10.5",
        [Glyph.Pin] = "M9.35 2.25 A1 1 0 0 1 10.8 2.2 L13.8 5.2 A1 1 0 0 1 13.75 6.65 L11.35 8.6 L10.25 11.45 A0.65 0.65 0 0 1 9.2 11.7 L4.3 6.8 A0.65 0.65 0 0 1 4.55 5.75 L7.4 4.65 Z M6.75 9.25 L2.5 13.5",
        [Glyph.Unpin] = "M9.35 2.25 A1 1 0 0 1 10.8 2.2 L13.8 5.2 A1 1 0 0 1 13.75 6.65 L11.35 8.6 L10.25 11.45 A0.65 0.65 0 0 1 9.2 11.7 L4.3 6.8 A0.65 0.65 0 0 1 4.55 5.75 L7.4 4.65 Z M6.75 9.25 L2.5 13.5;x M3.5 2 L14 12.5",
        [Glyph.Select] = "r 2.5 2.5 11 11 2;M5.5 8.5 L7.5 10.5 L11.5 6.5",
        [Glyph.Tidy] = "M1.5 3.5 H14.5 M1.5 7.5 H6.5 M1.5 11.5 H5.5 M9.5 8.5 L14.5 13.5 M14.5 8.5 L9.5 13.5",
        [Glyph.Trash] = "M2.5 4.5 H13.5 M6.5 4.5 V3.5 A1 1 0 0 1 7.5 2.5 H8.5 A1 1 0 0 1 9.5 3.5 V4.5 M3.5 4.5 V12.5 A2 2 0 0 0 5.5 14.5 H10.5 A2 2 0 0 0 12.5 12.5 V4.5 M6.5 7.5 V11.5 M9.5 7.5 V11.5",
        [Glyph.Sparkle] = "f M6.5 3 C6.9 6.7 8.3 8.1 12 8.5 C8.3 8.9 6.9 10.3 6.5 14 C6.1 10.3 4.7 8.9 1 8.5 C4.7 8.1 6.1 6.7 6.5 3 Z;M12.5 1.5 V5.5 M10.5 3.5 H14.5",

        // Files and places
        [Glyph.Folder] = "M1.5 4.5 A2 2 0 0 1 3.5 2.5 H5.7 A1.6 1.6 0 0 1 6.85 3 L8.4 4.5 H12.5 A2 2 0 0 1 14.5 6.5 V11.5 A2 2 0 0 1 12.5 13.5 H3.5 A2 2 0 0 1 1.5 11.5 Z M1.5 6.5 H5.7 A1.6 1.6 0 0 0 6.85 6 L8.4 4.5",
        [Glyph.Notes] = "r 3.5 1.5 9 13 2;M6 5.5 H10 M6 8.5 H10 M6 11.5 H8",
        [Glyph.Open] = "M7 2.5 H4.5 A2 2 0 0 0 2.5 4.5 V11.5 A2 2 0 0 0 4.5 13.5 H11.5 A2 2 0 0 0 13.5 11.5 V9 M9.5 2.5 H13.5 V6.5 M13.5 2.5 L8 8",
        [Glyph.Save] = "M4.5 2.5 H10.7 A2 2 0 0 1 12.1 3.1 L12.9 3.9 A2 2 0 0 1 13.5 5.3 V11.5 A2 2 0 0 1 11.5 13.5 H4.5 A2 2 0 0 1 2.5 11.5 V4.5 A2 2 0 0 1 4.5 2.5 Z M5.5 2.5 V5.5 H9.5 V2.5 M4.5 13.5 V9.5 H11.5 V13.5",
        [Glyph.Download] = "M7.5 1.5 V9.5 M4.5 6.5 L7.5 9.5 L10.5 6.5 M2.5 10.5 V11.5 A2 2 0 0 0 4.5 13.5 H10.5 A2 2 0 0 0 12.5 11.5 V10.5",
        [Glyph.Terminal] = "r 1.5 2.5 13 11 2;M4.5 5.5 L6.5 7.5 L4.5 9.5 M8.5 10.5 H11.5",
        [Glyph.Code] = "M4.5 4.5 L1.5 7.5 L4.5 10.5 M11.5 4.5 L14.5 7.5 L11.5 10.5 M9.4 2.5 L6.6 12.5",
        [Glyph.Globe] = "o 8 8 6.5;M8 1.5 C4.7 5 4.7 11 8 14.5 C11.3 11 11.3 5 8 1.5 M2.1 5.5 H13.9 M2.1 10.5 H13.9",
        [Glyph.Apps] = "r 2.5 2.5 4 4 1;r 9.5 2.5 4 4 1;r 2.5 9.5 4 4 1;r 9.5 9.5 4 4 1",
        [Glyph.Keyboard] = "r 1.5 3.5 13 9 2;M5.5 9.5 H10.5;* 4 6.5 0.6;* 6.67 6.5 0.6;* 9.33 6.5 0.6;* 12 6.5 0.6",

        // The app
        [Glyph.Settings] = "M6.32 3.35 Q6.83 3.14 6.90 2.59 L6.96 2.07 Q7.03 1.52 7.58 1.52 L8.42 1.52 Q8.97 1.52 9.04 2.07 L9.10 2.59 Q9.17 3.14 9.68 3.35 L10.10 3.53 Q10.61 3.74 11.05 3.40 L11.46 3.07 Q11.90 2.73 12.28 3.12 L12.88 3.72 Q13.27 4.10 12.93 4.54 L12.60 4.95 Q12.26 5.39 12.47 5.90 L12.65 6.32 Q12.86 6.83 13.41 6.90 L13.93 6.96 Q14.48 7.03 14.48 7.58 L14.48 8.42 Q14.48 8.97 13.93 9.04 L13.41 9.10 Q12.86 9.17 12.65 9.68 L12.47 10.10 Q12.26 10.61 12.60 11.05 L12.93 11.46 Q13.27 11.90 12.88 12.28 L12.28 12.88 Q11.90 13.27 11.46 12.93 L11.05 12.60 Q10.61 12.26 10.10 12.47 L9.68 12.65 Q9.17 12.86 9.10 13.41 L9.04 13.93 Q8.97 14.48 8.42 14.48 L7.58 14.48 Q7.03 14.48 6.96 13.93 L6.90 13.41 Q6.83 12.86 6.32 12.65 L5.90 12.47 Q5.39 12.26 4.95 12.60 L4.54 12.93 Q4.10 13.27 3.72 12.88 L3.12 12.28 Q2.73 11.90 3.07 11.46 L3.40 11.05 Q3.74 10.61 3.53 10.10 L3.35 9.68 Q3.14 9.17 2.59 9.10 L2.07 9.04 Q1.52 8.97 1.52 8.42 L1.52 7.58 Q1.52 7.03 2.07 6.96 L2.59 6.90 Q3.14 6.83 3.35 6.32 L3.53 5.90 Q3.74 5.39 3.40 4.95 L3.07 4.54 Q2.73 4.10 3.12 3.72 L3.72 3.12 Q4.10 2.73 4.54 3.07 L4.95 3.40 Q5.39 3.74 5.90 3.53 Z;o 8 8 2",
        [Glyph.Power] = "M7.5 1.5 V7.5 M4.6 3.8 A5.5 5.5 0 1 0 10.4 3.8",
        [Glyph.Close] = "M3.5 3.5 L12.5 12.5 M12.5 3.5 L3.5 12.5",
        [Glyph.Check] = "M2.5 8.5 L5.5 11.5 L13.5 3.5",
        [Glyph.More] = "* 3.5 8 1.2;* 8 8 1.2;* 12.5 8 1.2",
        [Glyph.Plus] = "M7.5 2.5 V12.5 M2.5 7.5 H12.5",
        [Glyph.Enter] = "M13.5 3.5 V7.5 A2 2 0 0 1 11.5 9.5 H2.5 M5.5 6.5 L2.5 9.5 L5.5 12.5",
        [Glyph.Back] = "M9.5 3.5 L5.5 7.5 L9.5 11.5",
        [Glyph.Levels] = "M5.5 5.5 L7.5 3.5 L9.5 5.5 M5.5 9.5 L7.5 11.5 L9.5 9.5",

        // What the picker found
        [Glyph.Text] = "M2.5 3.5 H13.5 M2.5 6.5 H10.5 M2.5 9.5 H13.5 M2.5 12.5 H8.5",
        [Glyph.Star] = "M8 1.8 L9.9 5.7 L14.2 6.3 L11.1 9.3 L11.85 13.6 L8 11.55 L4.15 13.6 L4.9 9.3 L1.8 6.3 L6.1 5.7 Z",
        [Glyph.Button] = "r 1.5 4.5 13 6 3;M5.5 7.5 H10.5",
        [Glyph.Bar] = "r 1.5 3.5 13 9 2;M1.5 6.5 H14.5",
        [Glyph.Card] = "r 1.5 2.5 13 11 2;M1.5 8.5 H14.5 M4.5 11 H9.5",
        [Glyph.Group] = "r 1.5 2.5 5 4 1;r 9.5 2.5 5 4 1;r 1.5 9.5 13 4 1",
        [Glyph.Dot] = "* 8 8 7",
        [Glyph.Learned] = "o 7.5 7.5 4;M7.5 1.5 V5.5 M7.5 9.5 V13.5 M1.5 7.5 H5.5 M9.5 7.5 H13.5",
    };

    // The Mac's icons for the bars, on a square of 24 with lines of 2, round corners of 4.5 and at most one
    // solid part. "b x y w h c" is a solid rectangle, "s path" a solid shape with its corners rounded off, and
    // "w thickness path" a line of another thickness, for slanted ones, which look thin.
    static readonly Dictionary<Glyph, string> Bold = new()
    {
        [Glyph.Camera] = "M2.5 10 A3.5 3.5 0 0 1 6 6.5 H7.1 L8.3 4.7 A2.3 2.3 0 0 1 10.2 3.6 H13.8 A2.3 2.3 0 0 1 15.7 4.7 L16.9 6.5 H18 A3.5 3.5 0 0 1 21.5 10 V16.5 A3.5 3.5 0 0 1 18 20 H6 A3.5 3.5 0 0 1 2.5 16.5 Z;* 12 13 3.7",
        [Glyph.Video] = "r 2 4.5 14 15 4.5;s M18.5 10 L21.7 7.4 A0.6 0.6 0 0 1 22.7 7.9 V16.1 A0.6 0.6 0 0 1 21.7 16.6 L18.5 14 Z",
        [Glyph.Window] = "r 2.5 4 19 16 4.5;M2.5 9 H21.5;f M2.5 9 V8.5 A4.5 4.5 0 0 1 7 4 H17 A4.5 4.5 0 0 1 21.5 8.5 V9 Z",
        [Glyph.Screen] = "r 2.5 4 19 16 4.5;b 7.3 8.8 9.4 6.4 1",
        [Glyph.Page] = "M7 20 A4.5 4.5 0 0 1 2.5 15.5 V8.5 A4.5 4.5 0 0 1 7 4 H17 A4.5 4.5 0 0 1 21.5 8.5 V15.5 A4.5 4.5 0 0 1 17 20;w 3 M12 9.5 V15;s M7.1 15 H16.9 L12 22 Z",
        [Glyph.Several] = "M8.5 3 H16 A5 5 0 0 1 21 8 V15.5;b 3.5 8.5 11.5 11.5 3.3",
        [Glyph.Record] = "o 12 12 8.7;* 12 12 4.8",
        [Glyph.Stop] = "b 5.5 5.5 13 13 3.5",
        [Glyph.Mark] = "M12 3.5 H8 A4.5 4.5 0 0 0 3.5 8 V16 A4.5 4.5 0 0 0 8 20.5 H16 A4.5 4.5 0 0 0 20.5 16 V12;s M9.2 14.8 L10 11.1 L17.6 3.5 A2.05 2.05 0 0 1 20.5 6.4 L12.9 14 Z",
        [Glyph.Wand] = "w 3.2 M4 20 L12 12;s M16.3 2.2 C16.8 5.5 18.4 7.1 21.7 7.6 C18.4 8.1 16.8 9.7 16.3 13 C15.8 9.7 14.2 8.1 10.9 7.6 C14.2 7.1 15.8 5.5 16.3 2.2 Z;s M6.2 3.8 C6.45 5.6 7.3 6.45 9.1 6.7 C7.3 6.95 6.45 7.8 6.2 9.6 C5.95 7.8 5.1 6.95 3.3 6.7 C5.1 6.45 5.95 5.6 6.2 3.8 Z;s M18 15.3 C18.25 17.1 19.1 17.95 20.9 18.2 C19.1 18.45 18.25 19.3 18 21.1 C17.75 19.3 16.9 18.45 15.1 18.2 C16.9 17.95 17.75 17.1 18 15.3 Z",
        [Glyph.Close] = "w 2.5 M5 5 L19 19 M19 5 L5 19",
        [Glyph.Box] = "r 2.5 4 19 16 4.5",
        [Glyph.Arrow] = "w 2.5 M4.5 19.5 L19 5;M8.5 4.5 H19.5 V15.5",
        [Glyph.Pencil] = "M3.5 20.5 L4.7 15.3 L16 4 A2.83 2.83 0 0 1 20 8 L8.7 19.3 Z;s M13 7 L17 11 L20 8 A2.83 2.83 0 0 0 16 4 Z",
        [Glyph.Undo] = "w 2.5 M8.5 3.5 L3.5 8.5 L8.5 13.5;M4 8.5 H14.5 A5.75 5.75 0 0 1 14.5 20 H11",
        [Glyph.Check] = "w 2.8 M3.8 12.8 L9.2 18.2 L20.2 6",
        [Glyph.Trash] = "M4 6.5 H20 M9 6.3 A3 3 0 0 1 15 6.3 M6 6.5 V17 A3.5 3.5 0 0 0 9.5 20.5 H14.5 A3.5 3.5 0 0 0 18 17 V6.5 M10 11 V16 M14 11 V16",
        [Glyph.Back] = "w 2.5 M15 4.5 L7.5 12 L15 19.5",
        [Glyph.Crop] = "M7 3 V13.5 A3.5 3.5 0 0 0 10.5 17 H21 M3 7 H13.5 A3.5 3.5 0 0 1 17 10.5 V21",
        [Glyph.Compare] = "M9 4 H7 A4.5 4.5 0 0 0 2.5 8.5 V15.5 A4.5 4.5 0 0 0 7 20 H9 M15 4 H17 A4.5 4.5 0 0 1 21.5 8.5 V15.5 A4.5 4.5 0 0 1 17 20 H15 M12 2 V22;* 12 12 3.6",
        [Glyph.Changes] = "r 2.5 3 13 13 4;r 8.5 8 13 13 4;f M12.5 8 H15.5 V12 A4 4 0 0 1 11.5 16 H8.5 V12 A4 4 0 0 1 12.5 8 Z",
        [Glyph.Row] = "r 2.5 4 7.5 16 3.2;b 14 4 7.5 16 3.2",
        [Glyph.Column] = "r 3.5 2.5 17 7.5 3.2;b 3.5 14 17 7.5 3.2",
        [Glyph.Grid] = "r 3 3 7 7 2.6;r 14 3 7 7 2.6;r 3 14 7 7 2.6;b 14 14 7 7 2.6",
    };

    public static IEnumerable<Glyph> All => Drawings.Keys;

    /// <summary>The ones with a bolder drawing for a bar.</summary>
    public static IEnumerable<Glyph> Bolder => Bold.Keys;

    /// <summary>
    /// The icon as filled shapes, <paramref name="pixels"/> wide, with its corner at 0, 0. The one
    /// returned is shared: do not change it.
    /// </summary>
    public static SKPath Shape(Glyph glyph, double pixels, bool bold = false) =>
        made.GetOrAdd((glyph, Math.Round(pixels, 2), bold), key => key.Bold && Bold.TryGetValue(key.Glyph, out var drawing)
            ? Make(drawing, key.Pixels / 24, 2) : Make(Drawings[key.Glyph], key.Pixels / 16, 1));

    static readonly ConcurrentDictionary<(Glyph Glyph, double Pixels, bool Bold), SKPath> made = new();

    /// <summary>
    /// The icon as an SVG path in points, for a screen of <paramref name="scale"/>. It has a speck in two
    /// corners, too small to see, so that what shows it takes the whole square for its size.
    /// </summary>
    public static string Data(Glyph glyph, double size, double scale, bool bold = false)
    {
        using var points = new SKPath(Shape(glyph, size * scale, bold));
        points.Transform(SKMatrix.CreateScale((float)(1 / scale), (float)(1 / scale)));
        return string.Create(CultureInfo.InvariantCulture, $"{points.ToSvgPathData()} M0 0h.001v.001z M{size} {size}h-.001v-.001z");
    }

    /// <summary>Draws it round a centre, on a canvas scaled to a screen's points. Lands on whole pixels when the canvas is not turned.</summary>
    public static void Draw(SKCanvas canvas, Glyph glyph, double centreX, double centreY, double size, SKColor color, bool bold = false)
    {
        var place = canvas.TotalMatrix;
        var scale = place.ScaleX;
        if (scale <= 0) return;
        var corner = place.MapPoint((float)(centreX - size / 2), (float)(centreY - size / 2));
        using var paint = new SKPaint { Color = color, IsAntialias = true };
        canvas.Save();
        canvas.SetMatrix(SKMatrix.CreateTranslation(MathF.Round(corner.X), MathF.Round(corner.Y)));
        canvas.DrawPath(Shape(glyph, size * scale, bold), paint);
        canvas.Restore();
    }

    static SKPath Make(string drawing, double scale, double thickness)
    {
        // Whole pixels thick, or a grey edge runs along every line at 125%, 150% and 175%.
        var line = Math.Max(Math.Round(thickness * scale, MidpointRounding.AwayFromZero), 1);
        // An odd line sits on the middle of a pixel, an even one between two.
        var middle = line % 2 == 1 ? 0.5 : 0;
        var parts = drawing.Split(';').Select(Part.Read).ToList();
        List<double> upright = [.. parts.SelectMany(p => p.Lines(vertical: true))], level = [.. parts.SelectMany(p => p.Lines(vertical: false))];
        Fit across = new(upright, scale, middle, line), down = new(level, scale, middle, line);
        // Slanted lines never fill their pixels, so an icon of those alone looks thin beside the others.
        var pressed = thickness == 1 && upright.Count + level.Count == 0 ? line * 1.25 : line;

        using var pen = new SKPaint
        {
            Style = SKPaintStyle.Stroke, StrokeWidth = (float)pressed, StrokeCap = SKStrokeCap.Round, StrokeJoin = SKStrokeJoin.Round,
        };
        var whole = new SKPath();
        foreach (var part in parts)
        {
            using var shape = part.Placed(across, down, scale, middle);
            if (part.Filled || part.Solid)
            {
                var under = whole;
                whole = under.Op(shape, SKPathOp.Union) ?? under;
                if (whole != under) under.Dispose();
                if (part.Filled) continue;
            }
            pen.StrokeWidth = (float)(part.Kind == 's' ? scale : part.Kind == 'w' ? line * part.Numbers[0] / thickness : pressed);
            if (part.Kind == 'x')
            {
                pen.StrokeWidth = (float)(3 * line);
                using var gap = pen.GetFillPath(shape);
                pen.StrokeWidth = (float)pressed;
                var crossed = whole;
                whole = crossed.Op(gap, SKPathOp.Difference) ?? crossed;
                if (whole != crossed) crossed.Dispose();
            }
            using var outline = pen.GetFillPath(shape);
            // As one shape, or two lines that cross would cut each other out.
            using var clean = outline.Simplify();
            var before = whole;
            whole = before.Op(clean ?? outline, SKPathOp.Union) ?? before;
            if (whole != before) before.Dispose();
        }
        return whole.Simplify() ?? whole;
    }

    /// <summary>Where a coordinate goes: the straight lines to whole pixels, and the rest along with the nearest ones.</summary>
    sealed class Fit
    {
        readonly List<(double From, double To)> stops = [];
        readonly double scale;

        public Fit(IEnumerable<double> lines, double scale, double middle, double width)
        {
            this.scale = scale;
            foreach (var at in lines.Distinct().Order())
            {
                var to = Math.Round(at * scale - middle, MidpointRounding.AwayFromZero) + middle;
                // Two lines never run together.
                if (stops.Count > 0 && at - stops[^1].From >= 2) to = Math.Max(to, stops[^1].To + width + 1);
                stops.Add((at, to));
            }
        }

        public double Of(double value)
        {
            if (stops.Count == 0) return value * scale;
            if (value <= stops[0].From) return stops[0].To + (value - stops[0].From) * scale;
            for (var i = 1; i < stops.Count; i++)
            {
                if (value > stops[i].From) continue;
                var (a, b) = (stops[i - 1], stops[i]);
                return a.To + (value - a.From) / (b.From - a.From) * (b.To - a.To);
            }
            return stops[^1].To + (value - stops[^1].From) * scale;
        }
    }

    sealed record Part(char Kind, double[] Numbers, string Path)
    {
        public bool Filled => Kind is 'f' or '*';
        /// <summary>Filled, and with a line round it.</summary>
        public bool Solid => Kind is 'b' or 's';

        public static Part Read(string text) => text[1] != ' ' ? new('m', [], text)
            : text[0] is 'f' or 'x' or 's' ? new(text[0], [], text[2..])
            : text[0] == 'w' ? new('w', [double.Parse(text.Split(' ')[1], CultureInfo.InvariantCulture)], text[text.IndexOf('M')..])
            : new(text[0], text[2..].Split(' ').Select(n => double.Parse(n, CultureInfo.InvariantCulture)).ToArray(), "");

        /// <summary>The places of its upright lines, or of its level ones.</summary>
        public IEnumerable<double> Lines(bool vertical)
        {
            if (Kind is 'r' or 'b') return vertical ? [Numbers[0], Numbers[0] + Numbers[2]] : [Numbers[1], Numbers[1] + Numbers[3]];
            if (Kind is not ('m' or 'w')) return [];
            var found = new List<double>();
            using var path = SKPath.ParseSvgPathData(Path);
            using var each = path.CreateRawIterator();
            var points = new SKPoint[4];
            SKPoint start = default, last = default;
            while (each.Next(points) is var verb && verb != SKPathVerb.Done)
            {
                if (verb == SKPathVerb.Move) start = points[0];
                // The line that closes a shape has no points of its own.
                if (verb == SKPathVerb.Close) (points[0], points[1]) = (last, start);
                else last = points[verb switch { SKPathVerb.Move => 0, SKPathVerb.Line => 1, SKPathVerb.Cubic => 3, _ => 2 }];
                if (verb is not (SKPathVerb.Line or SKPathVerb.Close) || SKPoint.Distance(points[0], points[1]) < 0.01) continue;
                var (from, to) = vertical ? (points[0].X, points[1].X) : (points[0].Y, points[1].Y);
                if (Math.Abs(from - to) < 0.001) found.Add(Math.Round(from, 3));
            }
            return found;
        }

        public SKPath Placed(Fit across, Fit down, double scale, double middle)
        {
            SKPoint At(double x, double y) => new((float)across.Of(x), (float)down.Of(y));
            var placed = new SKPath();
            switch (Kind)
            {
                case 'r' or 'b':
                    var (from, to) = (At(Numbers[0], Numbers[1]), At(Numbers[0] + Numbers[2], Numbers[1] + Numbers[3]));
                    var corner = (float)(Numbers[4] * scale);
                    placed.AddRoundRect(new SKRect(from.X, from.Y, to.X, to.Y), corner, corner);
                    break;
                case 'o' or '*':
                {
                    // As wide as it is high, and its four sides on whole pixels. A dot has its edges there.
                    var centre = At(Numbers[0], Numbers[1]);
                    var side = Kind == '*' ? 0 : middle;
                    var width = Math.Max(Math.Round(2 * Numbers[2] * scale), 1);
                    double Side(double at) => Math.Round(at - width / 2 - side, MidpointRounding.AwayFromZero) + side + width / 2;
                    placed.AddCircle((float)Side(centre.X), (float)Side(centre.Y), (float)(width / 2));
                    break;
                }
                default:
                {
                    using var path = SKPath.ParseSvgPathData(Path);
                    using var each = path.CreateRawIterator();
                    var points = new SKPoint[4];
                    SKPoint On(int i) => At(points[i].X, points[i].Y);
                    while (each.Next(points) is var verb && verb != SKPathVerb.Done)
                    {
                        switch (verb)
                        {
                            case SKPathVerb.Move: placed.MoveTo(On(0)); break;
                            case SKPathVerb.Line: placed.LineTo(On(1)); break;
                            case SKPathVerb.Quad: placed.QuadTo(On(1), On(2)); break;
                            case SKPathVerb.Conic: placed.ConicTo(On(1), On(2), each.ConicWeight()); break;
                            case SKPathVerb.Cubic: placed.CubicTo(On(1), On(2), On(3)); break;
                            case SKPathVerb.Close: placed.Close(); break;
                        }
                    }
                    break;
                }
            }
            return placed;
        }
    }
}
