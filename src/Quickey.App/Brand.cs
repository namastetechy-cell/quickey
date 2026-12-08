using Quickey.Core.Licensing;

namespace Quickey.App;

/// <summary>
/// Store and website details. Licenses are sold through Dodo Payments (live mode). To test with
/// test-mode keys, point <see cref="LicenseServer"/> at <see cref="LicenseServer.Test"/> with the
/// test-mode product IDs, which differ from the live ones.
/// </summary>
public static class Brand
{
    public const string Name = "MorfPop";

    /// <summary>MorfPop Pro ($) and MorfPop Pro (India, ₹). A key from either one unlocks Pro.</summary>
    public static readonly LicenseServer LicenseServer = new(LicenseServer.Live, ["pdt_0Ntco7pCOsDaHhhmyr56X", "pdt_0NtcoiRCoMwP778upxzsK"]);

    public const string Website = "https://namastetechy-cell.github.io/quickey-releases/";

    /// <summary>"Get Pro" opens the website's pricing, which offers the dollar and India (UPI) checkouts.</summary>
    public static readonly string CheckoutUrl = Website + "#pricing";

    public static readonly string SupportEmail = "help.morfpop@gmail.com";

    /// <summary>Public repo whose GitHub Releases hold the installers; also the auto-update feed.</summary>
    public const string UpdateFeed = "https://github.com/namastetechy-cell/quickey-releases";

    /// <summary>Where people download the installer.</summary>
    public const string DownloadUrl = UpdateFeed + "/releases/latest/download/MorfPop-win-Setup.exe";

    public static bool IsStoreConfigured => LicenseServer.ProductIds.Count > 0;
}
