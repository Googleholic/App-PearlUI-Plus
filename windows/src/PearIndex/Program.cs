using System.ComponentModel;
using System.Security.Principal;
using PearUI.Index;

// PearIndex install <user's SID>   makes it a service that answers this user, and starts it   (as administrator)
// PearIndex uninstall              takes it away again                                        (as administrator)
// PearIndex run <user's SID>       what Windows starts
try
{
    switch (args)
    {
        case ["install", var sid]: Service.Install(Person(sid)); return 0;
        case ["uninstall"]: Service.Uninstall(); return 0;
        case ["run", var sid]: return Service.Run(Person(sid));
        default: return 87;
    }
}
catch (Win32Exception ex) { return ex.NativeErrorCode; }
catch (Exception ex) when (ex is ArgumentException) { return 87; }
catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return 5; }

// One person's own account, never a group: "Everyone" would open it to all.
static SecurityIdentifier Person(string sid)
{
    var s = new SecurityIdentifier(sid);
    return s.IsAccountSid() && sid.StartsWith("S-1-5-21-", StringComparison.Ordinal) || sid.StartsWith("S-1-12-1-", StringComparison.Ordinal) ? s : throw new ArgumentException(null, nameof(sid));
}
