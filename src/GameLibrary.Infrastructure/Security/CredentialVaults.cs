using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using GameLibrary.Application.Ports;

namespace GameLibrary.Infrastructure.Security;

/// <summary>Stores secrets in Windows Credential Manager, scoped to the signed-in Windows user.</summary>
public sealed partial class WindowsCredentialVault : ISecretVault
{
    private const uint GenericCredential = 1;
    private const uint PersistLocalMachine = 2;
    private const int ElementNotFound = 1168;

    public Task StoreAsync(string reference, string secret, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        RequireWindows();
        var bytes = Encoding.Unicode.GetBytes(secret);
        var blob = Marshal.AllocCoTaskMem(bytes.Length);
        try
        {
            Marshal.Copy(bytes, 0, blob, bytes.Length);
            var credential = new NativeCredential
            {
                Type = GenericCredential,
                TargetName = reference,
                CredentialBlobSize = (uint)bytes.Length,
                CredentialBlob = blob,
                Persist = PersistLocalMachine,
                UserName = Environment.UserName,
            };
            if (!CredWrite(ref credential, 0)) throw new InvalidOperationException("Windows Credential Manager refused to store the secret.");
        }
        finally
        {
            Marshal.FreeCoTaskMem(blob);
        }

        return Task.CompletedTask;
    }

    public Task<string?> GetAsync(string reference, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        RequireWindows();
        if (!CredRead(reference, GenericCredential, 0, out var pointer)) return Task.FromResult<string?>(null);
        try
        {
            var credential = Marshal.PtrToStructure<NativeCredential>(pointer);
            var secret = credential.CredentialBlobSize == 0 ? string.Empty : Marshal.PtrToStringUni(credential.CredentialBlob, (int)credential.CredentialBlobSize / 2);
            return Task.FromResult<string?>(secret);
        }
        finally
        {
            CredFree(pointer);
        }
    }

    public Task RemoveAsync(string reference, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        RequireWindows();
        if (!CredDelete(reference, GenericCredential, 0) && Marshal.GetLastPInvokeError() != ElementNotFound)
            throw new InvalidOperationException("Windows Credential Manager refused to remove the secret.");
        return Task.CompletedTask;
    }

    private static void RequireWindows()
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("Secret storage on this operating system is not implemented yet.");
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NativeCredential
    {
        public uint Flags;
        public uint Type;
        public string TargetName;
        public string Comment;
        public FILETIME LastWritten;
        public uint CredentialBlobSize;
        public IntPtr CredentialBlob;
        public uint Persist;
        public uint AttributeCount;
        public IntPtr Attributes;
        public string TargetAlias;
        public string UserName;
    }

    [DllImport("Advapi32.dll", EntryPoint = "CredWriteW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CredWrite(ref NativeCredential credential, uint flags);

    [DllImport("Advapi32.dll", EntryPoint = "CredReadW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CredRead(string target, uint type, uint flags, out IntPtr credential);

    [DllImport("Advapi32.dll", EntryPoint = "CredDeleteW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CredDelete(string target, uint type, uint flags);

    [DllImport("Advapi32.dll", SetLastError = true)]
    private static extern void CredFree(IntPtr credential);
}

/// <summary>Keeps secrets only in memory. Used by sandboxed profiles so tests never touch the real vault.</summary>
public sealed class InMemoryVault : ISecretVault
{
    private readonly Dictionary<string, string> _secrets = new(StringComparer.Ordinal);
    private readonly Lock _gate = new();

    public Task StoreAsync(string reference, string secret, CancellationToken cancellationToken)
    {
        lock (_gate) _secrets[reference] = secret;
        return Task.CompletedTask;
    }

    public Task<string?> GetAsync(string reference, CancellationToken cancellationToken)
    {
        lock (_gate) return Task.FromResult(_secrets.GetValueOrDefault(reference));
    }

    public Task RemoveAsync(string reference, CancellationToken cancellationToken)
    {
        lock (_gate) _secrets.Remove(reference);
        return Task.CompletedTask;
    }
}
