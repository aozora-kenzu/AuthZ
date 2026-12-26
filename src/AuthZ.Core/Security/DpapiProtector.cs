using System.Security.Cryptography;
using System.Text;

namespace AuthZ.Core.Security;

// Enkripsi lokal berbasis Windows DPAPI (CurrentUser) tanpa menyimpan kunci di Registry/%AppData%
public static class DpapiProtector
{
    private static readonly byte[] AppEntropy = Encoding.UTF8.GetBytes("AuthZ.PortableVault.DPAPI.v1");

    public static byte[] Protect(byte[] plainBytes)
    {
        if (plainBytes.Length == 0)
        {
            return [];
        }

        return ProtectedData.Protect(plainBytes, AppEntropy, DataProtectionScope.CurrentUser);
    }

    public static byte[] Unprotect(byte[] protectedBytes)
    {
        if (protectedBytes.Length == 0)
        {
            return [];
        }

        return ProtectedData.Unprotect(protectedBytes, AppEntropy, DataProtectionScope.CurrentUser);
    }
}
