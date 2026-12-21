namespace Doka.Scim;

/// <summary>The canonical values of the attributes of RFC 7643 and RFC 9944.</summary>
[PublicAPI]
public static class ScimCanonicalValues
{
    /// <summary>A work email, phone number or address.</summary>
    public const string Work = "work";

    /// <summary>A home email, phone number or address.</summary>
    public const string Home = "home";

    /// <summary>Another email, phone number, address or messaging service.</summary>
    public const string Other = "other";

    /// <summary>A mobile phone number.</summary>
    public const string Mobile = "mobile";

    /// <summary>A fax number.</summary>
    public const string Fax = "fax";

    /// <summary>A pager number.</summary>
    public const string Pager = "pager";

    /// <summary>The AIM messaging service.</summary>
    public const string Aim = "aim";

    /// <summary>The Google Talk messaging service.</summary>
    public const string Gtalk = "gtalk";

    /// <summary>The ICQ messaging service.</summary>
    public const string Icq = "icq";

    /// <summary>The XMPP messaging service.</summary>
    public const string Xmpp = "xmpp";

    /// <summary>The MSN messaging service.</summary>
    public const string Msn = "msn";

    /// <summary>The Skype messaging service.</summary>
    public const string Skype = "skype";

    /// <summary>The QQ messaging service.</summary>
    public const string Qq = "qq";

    /// <summary>The Yahoo messaging service.</summary>
    public const string Yahoo = "yahoo";

    /// <summary>A full-size photo.</summary>
    public const string Photo = "photo";

    /// <summary>A thumbnail photo.</summary>
    public const string Thumbnail = "thumbnail";

    /// <summary>A direct group membership.</summary>
    public const string Direct = "direct";

    /// <summary>A membership through a nested group.</summary>
    public const string Indirect = "indirect";

    /// <summary>An EndpointApp that controls devices.</summary>
    public const string DeviceControl = "deviceControl";

    /// <summary>An EndpointApp that receives telemetry.</summary>
    public const string Telemetry = "telemetry";
}
