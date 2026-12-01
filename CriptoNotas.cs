using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

// ===================== Contas das notas com colegas =====================
// Iguais às da Ilha (CriptoNotas.swift). O contrato dos bytes está no docs/notas-compartilhadas-v1.md da Ilha.
static class CriptoNotas
{
    static readonly byte[] Info = Encoding.UTF8.GetBytes("ilha-notas v1");

    public static byte[] Publica(ECDiffieHellman k) { var q = k.ExportParameters(false).Q; return [0x04, .. q.X, .. q.Y]; }

    public static byte[] Compromisso(byte[] publica, byte[] numero) => SHA256.HashData([.. publica, .. numero]);

    // 6 dígitos: os 4 primeiros bytes do SHA-256 (big-endian) mod 1.000.000. A é quem pediu o pareamento.
    public static string Codigo(string idA, string idB, byte[] pubA, byte[] pubB, byte[] nA, byte[] nB) =>
        (BinaryPrimitives.ReadUInt32BigEndian(SHA256.HashData(
            [.. Encoding.UTF8.GetBytes(idA), .. Encoding.UTF8.GetBytes(idB), .. pubA, .. pubB, .. nA, .. nB])) % 1_000_000).ToString("D6");

    public static byte[] Chave(ECDiffieHellman minha, byte[] outra, byte[] nA, byte[] nB)
    {
        if (outra.Length != 65 || outra[0] != 0x04) throw new CryptographicException("Chave pública inválida.");
        using var o = ECDiffieHellman.Create(new ECParameters { Curve = ECCurve.NamedCurves.nistP256, Q = new ECPoint { X = outra[1..33], Y = outra[33..] } });
        return HKDF.DeriveKey(HashAlgorithmName.SHA256, minha.DeriveRawSecretAgreement(o.PublicKey), 32, [.. nA, .. nB], Info);
    }

    // AES-GCM: nonce (12) + cifra + tag (16). O dado extra é o id de quem manda + o id de quem recebe.
    public static byte[] Selar(byte[] texto, byte[] chave, string de, string para)
    {
        var nonce = RandomNumberGenerator.GetBytes(12); var cifra = new byte[texto.Length]; var tag = new byte[16];
        using var g = new AesGcm(chave, 16);
        g.Encrypt(nonce, texto, cifra, tag, Encoding.UTF8.GetBytes(de + para));
        return [.. nonce, .. cifra, .. tag];
    }

    public static byte[] Abrir(byte[] tudo, byte[] chave, string de, string para)
    {
        if (tudo.Length < 28) throw new CryptographicException("Mensagem curta.");
        var texto = new byte[tudo.Length - 28];
        using var g = new AesGcm(chave, 16);
        g.Decrypt(tudo[..12], tudo[12..^16], tudo[^16..], texto, Encoding.UTF8.GetBytes(de + para));
        return texto;
    }
}
