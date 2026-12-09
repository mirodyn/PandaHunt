namespace PandaHunt.Data;

/// <summary>
/// Game-wide settings edited on the admin page (/admin). Exactly one row (Id = 1).
/// Add new phases/switches here as properties (+ a migration) and expose them on the admin page.
/// </summary>
public class GameSettings
{
    public const int SingletonId = 1;
    public const int MaxCodeLength = 8;
    public const int MaxBonusPoints = 1000;
    public const int MaxQrBaseUrlLength = 200;

    public int Id { get; set; } = SingletonId;

    /// <summary>Phase 0: visitors must enter <see cref="Phase0Code"/> before they can register.</summary>
    public bool Phase0Enabled { get; set; }

    /// <summary>Stored normalized (no whitespace, upper case). The code page shows one box per character.</summary>
    public string Phase0Code { get; set; } = "";

    // Date/time switches. null = no limit. The hunt has no start of its own: it runs from the moment registration opens
    // (see GameSchedule), and ends at HuntEndsAt.
    public DateTimeOffset? RegistrationOpensAt { get; set; }
    public DateTimeOffset? RegistrationClosesAt { get; set; }
    public DateTimeOffset? HuntEndsAt { get; set; }

    /// <summary>
    /// Site address the "Body na zemi" QR codes point to, e.g. "https://www.pandahunt.cz" (no trailing slash).
    /// null = the address the admin page is open on. Logins are per hostname, so use the one players log in on.
    /// </summary>
    public string? QrBaseUrl { get; set; }

    public GameSettings Clone() => (GameSettings)MemberwiseClone();

    /// <summary>Removes whitespace and upper-cases, so " ab 12 " and "AB12" are the same code.</summary>
    public static string NormalizeCode(string? code) =>
        string.Concat((code ?? "").Where(c => !char.IsWhiteSpace(c))).ToUpperInvariant();
}
