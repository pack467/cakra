namespace Client.Service.Security;

public interface ISecretProtector
{
    byte[] Protect(byte[] plaintext);

    byte[] Unprotect(byte[] ciphertext);
}

public interface IFileAclSetter
{
    void RestrictToSystemAndAdmins(string filePath);
}
