using Android.Content;
using Android.Hardware.Biometrics;
using Android.OS;
using Java.Lang;

[assembly: Android.App.UsesPermission(Android.Manifest.Permission.UseBiometric)]

namespace DevOpsDeck.PhoneUi;

/// <summary>Android's own question who it is: a fingerprint or a face, or the phone's PIN, pattern or password.</summary>
internal static class Fingerprint
{
    private const int Allowed = (int)(BiometricManagerAuthenticators.BiometricStrong | BiometricManagerAuthenticators.DeviceCredential);

    /// <summary>The phone has a screen lock to ask for.</summary>
    internal static bool IsPossible(Context context) =>
        context.GetSystemService(Context.BiometricService) is BiometricManager manager && manager.CanAuthenticate(Allowed) == BiometricCode.Success;

    /// <summary>Asks; false when the person stopped it or Android did.</summary>
    internal static Task<bool> AskAsync(Context context, string title)
    {
        var answer = new Answer();
        new BiometricPrompt.Builder(context)
            .SetTitle(title)
            .SetAllowedAuthenticators(Allowed)
            .Build()
            .Authenticate(new CancellationSignal(), context.MainExecutor!, answer);
        return answer.Said;
    }

    private sealed class Answer : BiometricPrompt.AuthenticationCallback
    {
        private readonly TaskCompletionSource<bool> _said = new();

        internal Task<bool> Said => _said.Task;

        public override void OnAuthenticationSucceeded(BiometricPrompt.AuthenticationResult? result) => _said.TrySetResult(true);

        // Also when it was stopped. A finger that was not known is no end: Android asks again.
        public override void OnAuthenticationError(BiometricErrorCode errorCode, ICharSequence? errString) => _said.TrySetResult(false);
    }
}
