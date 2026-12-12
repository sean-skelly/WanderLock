using System.Security.Cryptography;
using System.Text;
using BLEUnlockWin.Model.Services;

namespace BLEUnlockWin.Platform;

/// <summary>
/// Secrets encrypted with DPAPI for the current Windows user (PLAN §1 "Secrets"), with app-specific entropy so
/// other apps running as the same user can't decrypt them by accident.
/// </summary>
public sealed class DpapiSecretProtector : ISecretProtector
{
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("BLEUnlockWin.Secrets.v1");

    public byte[] Protect(byte[] data) => ProtectedData.Protect(data, Entropy, DataProtectionScope.CurrentUser);

    public byte[] Unprotect(byte[] data) => ProtectedData.Unprotect(data, Entropy, DataProtectionScope.CurrentUser);
}
