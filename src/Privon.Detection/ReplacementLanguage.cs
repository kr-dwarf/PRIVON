namespace Privon.Detection;

/// <summary>
/// D3B0-A A.9 §22.5 -- extended only by an audited amendment (PRIVON 0.4.9, Controller-approved: English and Japanese). Adding a
/// member changes ONLY display and requires no change to AliasFamilyId, Occurrence,
/// CanonicalContractToken, CandidateSemanticIdentity, or any resolver behaviour.
/// </summary>
public enum ReplacementLanguage
{
    ContractDefault = 0,

    /// <summary>PRIVON 0.4.9 -- display only: English labels.</summary>
    English = 1,

    /// <summary>PRIVON 0.4.9 -- display only: Japanese labels.</summary>
    Japanese = 2,
}
