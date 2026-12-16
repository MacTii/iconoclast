using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;

namespace Iconoclast.Infrastructure.Ios;

// Iconoclast runs Apple's installer with administrator rights, so the download must carry a
// signature Windows accepts and that signature must be Apple's. HTTPS alone would trust whatever
// apple.com redirects to.
internal static class Authenticode
{
    private const string OrganizationOid = "2.5.4.10";

    public static bool IsSignedBy(string path, string organization) =>
        OperatingSystem.IsWindows() && IsTrusted(path) && SignerOrganization(path) == organization;

    private static string? SignerOrganization(string path)
    {
        try
        {
            // The certificate is only read for its name here; WinVerifyTrust already checked it.
#pragma warning disable SYSLIB0057
            using var certificate = new X509Certificate2(X509Certificate.CreateFromSignedFile(path));
#pragma warning restore SYSLIB0057
            return certificate.SubjectName.EnumerateRelativeDistinguishedNames()
                .Where(name => name.GetSingleElementType().Value == OrganizationOid)
                .Select(name => name.GetSingleElementValue())
                .FirstOrDefault();
        }
        catch (System.Security.Cryptography.CryptographicException)
        {
            return null;
        }
    }

    private static bool IsTrusted(string path)
    {
        var fileInfo = new WinTrustFileInfo
        {
            cbStruct = (uint)Marshal.SizeOf<WinTrustFileInfo>(),
            pcwszFilePath = path
        };
        var fileInfoPtr = Marshal.AllocHGlobal(Marshal.SizeOf<WinTrustFileInfo>());
        try
        {
            Marshal.StructureToPtr(fileInfo, fileInfoPtr, fDeleteOld: false);
            var data = new WinTrustData
            {
                cbStruct = (uint)Marshal.SizeOf<WinTrustData>(),
                dwUIChoice = WtdUiNone,
                dwUnionChoice = WtdChoiceFile,
                pFile = fileInfoPtr
            };
            var action = GenericVerifyV2;
            return WinVerifyTrust(NoWindow, ref action, ref data) == 0;
        }
        finally
        {
            Marshal.DestroyStructure<WinTrustFileInfo>(fileInfoPtr);
            Marshal.FreeHGlobal(fileInfoPtr);
        }
    }

    // WINTRUST_ACTION_GENERIC_VERIFY_V2: the Authenticode policy Windows applies to downloads.
    private static readonly Guid GenericVerifyV2 = new("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");
    // INVALID_HANDLE_VALUE: never show a dialog.
    private static readonly IntPtr NoWindow = new(-1);
    private const uint WtdUiNone = 2;
    private const uint WtdChoiceFile = 1;

    [DllImport("wintrust.dll", ExactSpelling = true)]
    private static extern int WinVerifyTrust(IntPtr hwnd, ref Guid action, ref WinTrustData data);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WinTrustFileInfo
    {
        public uint cbStruct;
        public string pcwszFilePath;
        public IntPtr hFile;
        public IntPtr pgKnownSubject;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WinTrustData
    {
        public uint cbStruct;
        public IntPtr pPolicyCallbackData;
        public IntPtr pSIPClientData;
        public uint dwUIChoice;
        public uint fdwRevocationChecks;
        public uint dwUnionChoice;
        public IntPtr pFile;
        public uint dwStateAction;
        public IntPtr hWVTStateData;
        public IntPtr pwszURLReference;
        public uint dwProvFlags;
        public uint dwUIContext;
        public IntPtr pSignatureSettings;
    }
}
