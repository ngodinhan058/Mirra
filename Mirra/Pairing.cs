using System;
using System.IO;
using System.Security.Cryptography;
using System.Windows;

namespace Mirra;
public partial class MainWindow
{
    sealed record TrustedPhone(byte[] Certificate,byte[] Credential)
    {
        internal string Code => Convert.ToHexString(Certificate,0,8);
        internal bool MatchesCode(string code) => Code.Equals(code,StringComparison.OrdinalIgnoreCase);
        static readonly string PathName = Path.Combine(Environment.GetFolderPath(
            Environment.SpecialFolder.LocalApplicationData),"Mirra","viewer.dat");

        internal byte[] Protect()
        {
            if (Certificate.Length != 32 || Credential.Length != 32) throw new InvalidDataException();
            byte[] data = new byte[64];
            Certificate.CopyTo(data,0);
            Credential.CopyTo(data,32);
            try { return ProtectedData.Protect(data,null,DataProtectionScope.CurrentUser); }
            finally { CryptographicOperations.ZeroMemory(data); }
        }

        internal static TrustedPhone Unprotect(byte[] cipher)
        {
            var data = ProtectedData.Unprotect(cipher,null,DataProtectionScope.CurrentUser);
            try {
                if (data.Length != 64) throw new InvalidDataException();
                return new TrustedPhone(data[..32],data[32..]);
            }
            finally { CryptographicOperations.ZeroMemory(data); }
        }

        internal void Save()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(PathName)!);
            File.WriteAllBytes(PathName+".tmp",Protect());
            File.Move(PathName+".tmp",PathName,true);
        }

        internal static TrustedPhone? Load()
        {
            try { return Unprotect(File.ReadAllBytes(PathName)); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or CryptographicException or InvalidDataException) {
                return null;
            }
        }

        internal static void Forget() => File.Delete(PathName);

        internal bool Recognizes(byte[] reply,byte[] packet)
        {
            if (packet.Length != reply.Length+32 || !packet.AsSpan(0,reply.Length).SequenceEqual(reply)) return false;
            var expected = HMACSHA256.HashData(SHA256.HashData(Credential),reply);
            return CryptographicOperations.FixedTimeEquals(expected,packet.AsSpan(reply.Length));
        }
    }

    void ForgetPhone(object sender,RoutedEventArgs args)
    {
        if (castSession != null) return;
        try { TrustedPhone.Forget(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) {
            CastStatus.Text = "Không thể xóa thông tin ghép nối trên máy tính.";
            return;
        }
        CastCode.Clear();
        CastPin.Clear();
        CastStatus.Text = "Đã quên điện thoại. Để ghép lại, chọn Quên máy tính trong Mirra USB trên điện thoại.";
        StartDiscovery();
    }
}
