using LocalAuthentication;

namespace DevOpsDeck.PhoneUi;

/// <summary>iOS's own question who it is: Face ID or Touch ID, or the phone's passcode.</summary>
internal static class IosLock
{
    /// <summary>The question is over the app, which was not left for it.</summary>
    internal static bool IsAsking { get; private set; }

    /// <summary>The phone has a passcode, so there is something to ask with.</summary>
    internal static bool IsPossible
    {
        get
        {
            using var context = new LAContext();
            return context.CanEvaluatePolicy(LAPolicy.DeviceOwnerAuthentication, out _);
        }
    }

    /// <summary>What the phone knows its owner by besides the passcode.</summary>
    internal static LABiometryType Kind
    {
        get
        {
            // The kind is known only after it was asked whether it can be asked.
            using var context = new LAContext();
            _ = context.CanEvaluatePolicy(LAPolicy.DeviceOwnerAuthentication, out _);
            return context.BiometryType;
        }
    }

    /// <summary>Asks. Anything but a real yes is no: stopped, failed or not asked at all.</summary>
    internal static async Task<bool> AskAsync(string reason)
    {
        IsAsking = true;
        try
        {
            using var context = new LAContext();
            var said = new TaskCompletionSource<bool>();
            context.EvaluatePolicy(LAPolicy.DeviceOwnerAuthentication, reason, (success, error) => said.TrySetResult(success && error is null));
            return await said.Task;
        }
#pragma warning disable CA1031 // Whatever goes wrong with the question, the answer is no.
        catch (Exception)
#pragma warning restore CA1031
        {
            return false;
        }
        finally
        {
            IsAsking = false;
        }
    }
}
