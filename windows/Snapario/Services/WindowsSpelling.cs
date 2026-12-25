using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using Snapario.Core;

namespace Snapario.Services;

/// <summary>
/// The English dictionary of Windows' own spell checker, as the Mac asks its English one. Without
/// it every word counts as known, so a plain name is not looked for in pictures.
/// </summary>
sealed class WindowsSpelling : ISpelling
{
    /// <summary>What was asked before. Projects are asked about on many threads, each time they are read.</summary>
    readonly ConcurrentDictionary<string, bool> known = new(StringComparer.Ordinal);

    public bool IsMisspelled(string word) => known.GetOrAdd(word, Check);

    static bool Check(string word)
    {
        ISpellCheckerFactory? factory = null;
        ISpellChecker? checker = null;
        IEnumSpellingError? errors = null;
        try
        {
            factory = (ISpellCheckerFactory)new SpellCheckerFactory();
            if (new[] { "en-US", "en-GB" }.FirstOrDefault(factory.IsSupported) is not string language) return false;
            checker = factory.CreateSpellChecker(language);
            errors = checker.Check(word);
            // S_OK comes with an error, S_FALSE says there is none.
            if (errors.Next(out var error) != 0) return false;
            if (error != IntPtr.Zero) Marshal.Release(error);
            return true;
        }
        catch (Exception e) when (e is COMException or InvalidCastException or ArgumentException)
        {
            Trail.Note($"[projects] Could not check a word: {e.HResult}");
            return false;
        }
        finally
        {
            foreach (var each in new object?[] { errors, checker, factory })
                if (each is not null) Marshal.ReleaseComObject(each);
        }
    }

    // spellcheck.h, up to the calls used here.

    [ComImport, Guid("7AB36653-1796-484B-BDFA-E74F1DB7C1DC")]
    class SpellCheckerFactory;

    [ComImport, Guid("8E018A9D-2415-4677-BF08-794EA61F94BB"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ISpellCheckerFactory
    {
        IntPtr SupportedLanguages();
        [return: MarshalAs(UnmanagedType.Bool)] bool IsSupported([MarshalAs(UnmanagedType.LPWStr)] string language);
        ISpellChecker CreateSpellChecker([MarshalAs(UnmanagedType.LPWStr)] string language);
    }

    [ComImport, Guid("B6FD0B71-E2BC-4653-8D05-F197E412770B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ISpellChecker
    {
        [return: MarshalAs(UnmanagedType.LPWStr)] string LanguageTag();
        IEnumSpellingError Check([MarshalAs(UnmanagedType.LPWStr)] string text);
    }

    [ComImport, Guid("803E3BD4-2828-4410-8290-418D1D73C762"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IEnumSpellingError
    {
        [PreserveSig] int Next(out IntPtr error);
    }
}
