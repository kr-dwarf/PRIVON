namespace Privon.Windows;

/// <summary>0.5.0 -- what happened to PRIVON's copy of original values (docs/restoration.md §6).</summary>
public enum PrivateCopyOutcome
{
    /// <summary>The copy was replaced by the given text.</summary>
    Replaced,
    /// <summary>The clipboard was emptied: the original values are gone.</summary>
    Cleared,
    /// <summary>The clipboard no longer carries PRIVON's mark -- someone copied something else. Nothing was touched.</summary>
    NotOwned,
    /// <summary>The clipboard could not be opened or emptied: the copy may still be there.</summary>
    Unavailable,
}
