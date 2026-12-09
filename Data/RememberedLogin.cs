using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace MoneyManagerPro.Data;

public sealed record RememberedLogin(string Username, string Password);

public static class RememberedLoginStore
{
    private const string TargetName = "MoneyManagerPro.RememberedLogin";
    private const uint GenericCredential = 1;
    private const uint PersistLocalMachine = 2;
    private const int ErrorNotFound = 1168;

    public static RememberedLogin? Load()
    {
        var secret = LoadSecret(TargetName);
        return secret is null ? null : JsonSerializer.Deserialize<RememberedLogin>(secret);
    }

    public static void Save(string username, string password) =>
        SaveSecret(TargetName, JsonSerializer.Serialize(new RememberedLogin(username, password)));

    public static void Delete() => DeleteSecret(TargetName);

    public static string? LoadSecret(string targetName)
    {
        if (!CredRead(targetName, GenericCredential, 0, out var credentialPointer))
        {
            var error = Marshal.GetLastWin32Error();
            if (error == ErrorNotFound)
                return null;
            throw new Win32Exception(error, "Could not read the saved sign-in from Windows Credential Manager.");
        }

        try
        {
            var credential = Marshal.PtrToStructure<NativeCredential>(credentialPointer);
            if (credential.CredentialBlob == IntPtr.Zero || credential.CredentialBlobSize == 0)
                return null;
            var blob = new byte[credential.CredentialBlobSize];
            Marshal.Copy(credential.CredentialBlob, blob, 0, blob.Length);
            try
            {
                return Encoding.UTF8.GetString(blob);
            }
            finally
            {
                System.Security.Cryptography.CryptographicOperations.ZeroMemory(blob);
            }
        }
        finally
        {
            CredFree(credentialPointer);
        }
    }

    public static void SaveSecret(string targetName, string secret)
    {
        if (string.IsNullOrWhiteSpace(targetName))
            throw new ArgumentException("Credential target is required.", nameof(targetName));
        var blob = Encoding.UTF8.GetBytes(secret);
        var blobPointer = Marshal.AllocHGlobal(blob.Length);
        try
        {
            Marshal.Copy(blob, 0, blobPointer, blob.Length);
            var credential = new NativeCredential
            {
                Type = GenericCredential,
                TargetName = targetName,
                CredentialBlobSize = (uint)blob.Length,
                CredentialBlob = blobPointer,
                Persist = PersistLocalMachine,
                UserName = targetName
            };
            if (!CredWrite(ref credential, 0))
                throw new Win32Exception(Marshal.GetLastWin32Error(), "Could not save the credential in Windows Credential Manager.");
        }
        finally
        {
            for (var index = 0; index < blob.Length; index++)
                Marshal.WriteByte(blobPointer, index, 0);
            Marshal.FreeHGlobal(blobPointer);
            System.Security.Cryptography.CryptographicOperations.ZeroMemory(blob);
        }
    }

    public static void DeleteSecret(string targetName)
    {
        if (!CredDelete(targetName, GenericCredential, 0))
        {
            var error = Marshal.GetLastWin32Error();
            if (error != ErrorNotFound)
                throw new Win32Exception(error, "Could not remove the credential from Windows Credential Manager.");
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NativeCredential
    {
        public uint Flags;
        public uint Type;
        [MarshalAs(UnmanagedType.LPWStr)] public string TargetName;
        [MarshalAs(UnmanagedType.LPWStr)] public string? Comment;
        public NativeFileTime LastWritten;
        public uint CredentialBlobSize;
        public IntPtr CredentialBlob;
        public uint Persist;
        public uint AttributeCount;
        public IntPtr Attributes;
        [MarshalAs(UnmanagedType.LPWStr)] public string? TargetAlias;
        [MarshalAs(UnmanagedType.LPWStr)] public string UserName;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeFileTime
    {
        public uint LowDateTime;
        public uint HighDateTime;
    }

    [DllImport("Advapi32.dll", EntryPoint = "CredReadW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CredRead(string target, uint type, uint flags, out IntPtr credential);

    [DllImport("Advapi32.dll", EntryPoint = "CredWriteW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CredWrite(ref NativeCredential credential, uint flags);

    [DllImport("Advapi32.dll", EntryPoint = "CredDeleteW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CredDelete(string target, uint type, uint flags);

    [DllImport("Advapi32.dll", EntryPoint = "CredFree", SetLastError = false)]
    private static extern void CredFree(IntPtr buffer);
}
