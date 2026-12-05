using AndroidX.Credentials;
using AndroidX.Credentials.Exceptions;
using Xamarin.GoogleAndroid.Libraries.Identity.GoogleId;
using SmallSteps.UI.Services;

namespace SmallSteps.Mobile;

/// <summary>
/// Google sign-in through Android's account picker (Credential Manager). It returns a Google ID token,
/// which the app's Firebase code turns into the same Ensō account as on the website.
/// Needs the app registered in Firebase with this signing key's SHA-1.
/// </summary>
/// <param name="webClientId">The project's "Web client" OAuth ID (google-services.json, client_type 3): Google issues
/// the token for it, so Firebase accepts it.</param>
public sealed class AndroidGoogleSignIn(string webClientId) : INativeSignIn
{
    public async Task<(string? IdToken, string? Error)> SignInAsync()
    {
        var activity = Platform.CurrentActivity;
        if (activity is null)
            return (null, "no-activity");

        var option = new GetSignInWithGoogleOption.Builder(webClientId).Build();
        var request = new GetCredentialRequest.Builder().AddCredentialOption(option).Build();
        try
        {
            var result = await CallAsync(done =>
                ICredentialManager.Create(activity).GetCredentialAsync(activity, request, null, AndroidX.Core.Content.ContextCompat.GetMainExecutor(activity), done));
            var credential = (result as GetCredentialResponse)?.Credential;
            if (credential is CustomCredential custom &&
                (custom.Type == GoogleIdTokenCredential.TypeGoogleIdTokenCredential ||
                 custom.Type == GoogleIdTokenCredential.TypeGoogleIdTokenSiwgCredential))
                return (GoogleIdTokenCredential.CreateFrom(custom.Data).IdToken, null);
            return (null, "unexpected-credential");
        }
        catch (CredentialError e) when (e.Java.Class.SimpleName == "GetCredentialCancellationException")
        {
            return (null, "cancelled");
        }
        catch (CredentialError e)
        {
            return (null, e.Java.Class.SimpleName);
        }
    }

    public async Task SignOutAsync()
    {
        var activity = Platform.CurrentActivity;
        if (activity is null)
            return;
        try
        {
            await CallAsync(done =>
                ICredentialManager.Create(activity).ClearCredentialStateAsync(new ClearCredentialStateRequest(), null, AndroidX.Core.Content.ContextCompat.GetMainExecutor(activity), done));
        }
        catch (CredentialError)
        {
            // nothing to forget
        }
    }

    private static Task<Java.Lang.Object?> CallAsync(Action<ICredentialManagerCallback> start)
    {
        var tcs = new TaskCompletionSource<Java.Lang.Object?>(TaskCreationOptions.RunContinuationsAsynchronously);
        start(new Done(tcs));
        return tcs.Task;
    }

    private sealed class Done(TaskCompletionSource<Java.Lang.Object?> tcs) : Java.Lang.Object, ICredentialManagerCallback
    {
        public void OnResult(Java.Lang.Object? result) => tcs.TrySetResult(result);

        public void OnError(Java.Lang.Object error) => tcs.TrySetException(new CredentialError(error));
    }

    private sealed class CredentialError(Java.Lang.Object java) : Exception(java.ToString())
    {
        public Java.Lang.Object Java { get; } = java;
    }
}
