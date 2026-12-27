#if FIXTURES
using System.Security.Cryptography;
using System.Text;
using Avalonia.Controls;
using DevOpsDeck.App.Shared.Updates;
using DevOpsDeck.Phone.Updates;
using DevOpsDeck.PhoneUi.Controls;

namespace DevOpsDeck.PhoneUi;

/// <summary>
/// The fixture build's row that shows each state of a new version, with nothing asked anywhere. The offer is an update file
/// signed here with a key that is thrown away and read by the app's own reader, so that reading one is tried on the phone too.
/// </summary>
internal static class PretendVersion
{
    internal enum State
    {
        AsBuilt,
        NewVersion,
        NewestVersion,
        NoAnswer,
        NotTrusted,
    }

    internal static State Chosen { get; private set; }

    internal static Control Row(Phone.PhoneApp app) => Ui.Setting(
        "Pretend a version", "this build only", Ui.Picker("Pretend a version", Enum.GetValues<State>(), Chosen, s => s.ToString(), s => Show(app, s)), "Pretend a version", null);

    private static void Show(Phone.PhoneApp app, State state)
    {
        Chosen = state;
        var now = app.Environment.Time.GetUtcNow();
        var looks = new PhoneUpdateState(PhoneUpdateAbility.Looks, LookedAt: now);
        app.Updates.Pretend(state switch
        {
            State.AsBuilt => new PhoneUpdateState(PhoneUpdateAbility.OwnBuild),
            State.NewVersion => looks with { Offer = Offer(app.Environment.Version) },
            State.NewestVersion => looks with { Answer = PhoneUpdateAnswer.Newest },
            State.NoAnswer => looks with { Problem = PhoneUpdateProblem.NoAnswer, Unanswered = true },
            State.NotTrusted => looks with { Problem = PhoneUpdateProblem.NotTrusted },
        });
    }

    private static PhoneOffer? Offer(string version)
    {
        if (!UpdateVersion.TryParse(version, out var current))
        {
            return null;
        }

        var next = $"{current.Number.Major}.{current.Number.Minor + 1}.0";
        var phone = $$"""{"name":"{{UpdateReader.PhoneFileName(next)}}","size":35651584,"sha256":"{{new string('a', 64)}}"}""";
        var json = Encoding.UTF8.GetBytes(
            $$"""{"app":"DevOpsDeck","format":1,"version":"{{next}}","files":[],"new":["Reply to a comment on a pull request","Choose the merge method for each repository"],"phone":{{phone}} }""");
        using var thrownAway = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var signature = thrownAway.SignData(json, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);
        byte[] file = [.. Encoding.UTF8.GetBytes($"DevOpsDeck update {Convert.ToBase64String(signature)}\n"), .. json];
        var (result, update) = UpdateReader.ReadForPhone(file, UpdateKey.FromPem(thrownAway.ExportSubjectPublicKeyInfoPem()), current);

        // Also that the key built into the app can be read here.
        return result == UpdateResult.Newer && UpdateKey.OfApp().IsSet ? new PhoneOffer(next, update!.Size, update.New) : null;
    }
}
#endif
