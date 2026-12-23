using Android.App;
using Android.Content;
using Android.Hardware.Biometrics;
using Android.OS;
using DevOpsDeck.Phone;

namespace DevOpsDeck.PhoneUi;

/// <summary>What Android says for the lock's rule (<see cref="LockRule"/>). It keeps nothing and listens to nothing.</summary>
internal static class PhoneState
{
    /// <summary>Null when Android does not say all of it: the app then asks.</summary>
    internal static PhoneMoment? Now()
    {
        try
        {
            var context = Application.Context;
            if (context.GetSystemService(Context.PowerService) is not PowerManager power
                || context.GetSystemService(Context.KeyguardService) is not KeyguardManager guard
                || context.GetSystemService(Context.BiometricService) is not BiometricManager people)
            {
                return null;
            }

            var awake = SystemClock.UptimeMillis();
            var sinceBoot = SystemClock.ElapsedRealtime();
            var known = people.GetLastAuthenticationTime(BiometricManagerAuthenticators.BiometricStrong | BiometricManagerAuthenticators.DeviceCredential);
            return new PhoneMoment(
                TimeSpan.FromMilliseconds(sinceBoot),
                TimeSpan.FromMilliseconds(sinceBoot - awake),
                known >= 0 ? TimeSpan.FromMilliseconds(known) : null,
                !power.IsInteractive || guard.IsKeyguardLocked);
        }
        catch (Java.Lang.Exception)
        {
            return null;
        }
    }
}
