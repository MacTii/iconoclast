namespace Iconoclast.Domain.Applications;

// What a sensitive permission gives an app access to, in the terms a phone owner thinks in.
// Several Android permissions map to one category (fine and coarse location are both Location).
public enum PrivacyCategory
{
    Location,
    Microphone,
    Camera,
    Contacts,
    Sms,
    Phone,
    Calendar,
    Files,
    BodySensors,
    SpecialAccess
}

public static class PrivacyCategories
{
    private const string AndroidPrefix = "android.permission.";

    private static readonly Dictionary<string, PrivacyCategory> ByPermission = new(StringComparer.Ordinal)
    {
        ["ACCESS_FINE_LOCATION"] = PrivacyCategory.Location,
        ["ACCESS_COARSE_LOCATION"] = PrivacyCategory.Location,
        ["ACCESS_BACKGROUND_LOCATION"] = PrivacyCategory.Location,
        ["ACCESS_MEDIA_LOCATION"] = PrivacyCategory.Location,
        ["RECORD_AUDIO"] = PrivacyCategory.Microphone,
        ["CAMERA"] = PrivacyCategory.Camera,
        ["READ_CONTACTS"] = PrivacyCategory.Contacts,
        ["WRITE_CONTACTS"] = PrivacyCategory.Contacts,
        ["GET_ACCOUNTS"] = PrivacyCategory.Contacts,
        ["SEND_SMS"] = PrivacyCategory.Sms,
        ["RECEIVE_SMS"] = PrivacyCategory.Sms,
        ["READ_SMS"] = PrivacyCategory.Sms,
        ["RECEIVE_MMS"] = PrivacyCategory.Sms,
        ["RECEIVE_WAP_PUSH"] = PrivacyCategory.Sms,
        ["READ_PHONE_STATE"] = PrivacyCategory.Phone,
        ["READ_PHONE_NUMBERS"] = PrivacyCategory.Phone,
        ["CALL_PHONE"] = PrivacyCategory.Phone,
        ["ANSWER_PHONE_CALLS"] = PrivacyCategory.Phone,
        ["READ_CALL_LOG"] = PrivacyCategory.Phone,
        ["WRITE_CALL_LOG"] = PrivacyCategory.Phone,
        ["PROCESS_OUTGOING_CALLS"] = PrivacyCategory.Phone,
        ["ADD_VOICEMAIL"] = PrivacyCategory.Phone,
        ["USE_SIP"] = PrivacyCategory.Phone,
        ["READ_CALENDAR"] = PrivacyCategory.Calendar,
        ["WRITE_CALENDAR"] = PrivacyCategory.Calendar,
        ["READ_EXTERNAL_STORAGE"] = PrivacyCategory.Files,
        ["WRITE_EXTERNAL_STORAGE"] = PrivacyCategory.Files,
        ["MANAGE_EXTERNAL_STORAGE"] = PrivacyCategory.Files,
        ["READ_MEDIA_IMAGES"] = PrivacyCategory.Files,
        ["READ_MEDIA_VIDEO"] = PrivacyCategory.Files,
        ["READ_MEDIA_AUDIO"] = PrivacyCategory.Files,
        ["BODY_SENSORS"] = PrivacyCategory.BodySensors,
        ["BODY_SENSORS_BACKGROUND"] = PrivacyCategory.BodySensors,
        ["ACTIVITY_RECOGNITION"] = PrivacyCategory.BodySensors,
        ["SYSTEM_ALERT_WINDOW"] = PrivacyCategory.SpecialAccess,
        ["PACKAGE_USAGE_STATS"] = PrivacyCategory.SpecialAccess,
        ["REQUEST_INSTALL_PACKAGES"] = PrivacyCategory.SpecialAccess,
        ["BIND_ACCESSIBILITY_SERVICE"] = PrivacyCategory.SpecialAccess,
        ["BIND_NOTIFICATION_LISTENER_SERVICE"] = PrivacyCategory.SpecialAccess,
        ["BIND_DEVICE_ADMIN"] = PrivacyCategory.SpecialAccess
    };

    public static PrivacyCategory? Of(string permission) =>
        permission.StartsWith(AndroidPrefix, StringComparison.Ordinal) &&
        ByPermission.TryGetValue(permission[AndroidPrefix.Length..], out var category)
            ? category
            : null;

    // App ops are what Android records when an app actually uses a permission, with the time.
    // Only ops that mean reaching the user's data or sensors are mapped; WIFI_SCAN, TOAST_WINDOW
    // and the like are bookkeeping.
    private static readonly Dictionary<string, PrivacyCategory> ByAppOp = new(StringComparer.Ordinal)
    {
        ["COARSE_LOCATION"] = PrivacyCategory.Location,
        ["FINE_LOCATION"] = PrivacyCategory.Location,
        ["MONITOR_LOCATION"] = PrivacyCategory.Location,
        ["MONITOR_HIGH_POWER_LOCATION"] = PrivacyCategory.Location,
        ["RECORD_AUDIO"] = PrivacyCategory.Microphone,
        ["CAMERA"] = PrivacyCategory.Camera,
        ["READ_CONTACTS"] = PrivacyCategory.Contacts,
        ["WRITE_CONTACTS"] = PrivacyCategory.Contacts,
        ["READ_SMS"] = PrivacyCategory.Sms,
        ["RECEIVE_SMS"] = PrivacyCategory.Sms,
        ["SEND_SMS"] = PrivacyCategory.Sms,
        ["READ_CALL_LOG"] = PrivacyCategory.Phone,
        ["CALL_PHONE"] = PrivacyCategory.Phone,
        ["READ_CALENDAR"] = PrivacyCategory.Calendar,
        ["BODY_SENSORS"] = PrivacyCategory.BodySensors
    };

    public static PrivacyCategory? OfAppOp(string op) =>
        ByAppOp.TryGetValue(op, out var category) ? category : null;

    // Files and special access have no op mapped here, so "no use on record" would be a false all-clear.
    public static bool IsUseRecorded(PrivacyCategory category) => ByAppOp.ContainsValue(category);

    public static string Title(PrivacyCategory category) => category switch
    {
        PrivacyCategory.Sms => "SMS",
        PrivacyCategory.BodySensors => "Body sensors",
        PrivacyCategory.SpecialAccess => "Special access",
        _ => category.ToString()
    };
}
