using QTranslateNext.Core.Models;

namespace QTranslateNext.Infrastructure.Storage;

/// <summary>Envoltorio de profiles.json con versión, legible a mano.</summary>
internal sealed class ProfilesDocument
{
    public string Version { get; set; } = "1.0.0";

    public List<TranslationProfile> Profiles { get; set; } = [];
}

/// <summary>Envoltorio de terminology.json con versión y fecha de modificación.</summary>
internal sealed class TerminologyDocument
{
    public string Version { get; set; } = "1.0.0";

    public DateTime LastModified { get; set; } = DateTime.UtcNow;

    public List<TermEntry> Entries { get; set; } = [];
}
