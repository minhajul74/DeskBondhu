using System.Security.Cryptography;
using System.Text;

namespace DeskBondhu.Core.Sessions;

// A signing key for one request. The private key never leaves this app's memory, so a signature proves
// that a message comes from the app that made or accepted the request.
public sealed class SessionKey : IDisposable
{
    private readonly ECDsa _key = ECDsa.Create(ECCurve.NamedCurves.nistP256);

    public string PublicKey => Convert.ToBase64String(_key.ExportSubjectPublicKeyInfo());

    public string SignOffer(Guid requestId, string offer) => Sign(OfferText(requestId, offer));

    // The signature also covers the offer, so the answer cannot be reused for another one.
    public string SignAnswer(Guid requestId, string offer, string answer) => Sign(AnswerText(requestId, offer, answer));

    public static bool VerifyOffer(string publicKey, Guid requestId, string offer, string signature) =>
        Verify(publicKey, OfferText(requestId, offer), signature);

    public static bool VerifyAnswer(string publicKey, Guid requestId, string offer, string answer, string signature) =>
        Verify(publicKey, AnswerText(requestId, offer, answer), signature);

    public void Dispose() => _key.Dispose();

    private string Sign(byte[] data) => Convert.ToBase64String(_key.SignData(data, HashAlgorithmName.SHA256));

    private static bool Verify(string publicKey, byte[] data, string signature)
    {
        try
        {
            using var key = ECDsa.Create();
            key.ImportSubjectPublicKeyInfo(Convert.FromBase64String(publicKey), out _);
            return key.KeySize == 256
                && key.VerifyData(data, Convert.FromBase64String(signature), HashAlgorithmName.SHA256);
        }
        catch (Exception ex) when (ex is FormatException or CryptographicException)
        {
            return false;
        }
    }

    // The app's old name stays in the signed text, so that older versions can still connect.
    private static byte[] OfferText(Guid requestId, string offer) =>
        Encoding.UTF8.GetBytes($"remotesoft-offer-v1\n{requestId}\n{offer}");

    private static byte[] AnswerText(Guid requestId, string offer, string answer) =>
        Encoding.UTF8.GetBytes($"remotesoft-answer-v1\n{requestId}\n{Hash(offer)}\n{answer}");

    private static string Hash(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
}
