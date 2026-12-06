using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
using SmallSteps.UI.Services;
using SmallSteps.Web;

var builder = WebAssemblyHostBuilder.CreateDefault(args);
builder.RootComponents.Add<App>("#app");
builder.RootComponents.Add<HeadOutlet>("head::after");

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<IBrowser, JsBrowser>();
builder.Services.AddSingleton<HabitStore>();

// Firebase web app settings (Firebase console → Project settings → Your apps). These identify the project and are
// safe to publish: Firestore security rules decide who can read or write (each user only their own data).
builder.Services.AddSingleton(new FirebaseSettings(
    ApiKey: "AIzaSyDWoqC0If8fc4PWXZUpjF2t4bGJxWWBiaI",
    AuthDomain: "small-steps-dea12.firebaseapp.com",
    ProjectId: "small-steps-dea12",
    StorageBucket: "small-steps-dea12.firebasestorage.app",
    MessagingSenderId: "714914329606",
    AppId: "1:714914329606:web:16ec6e7529a2224bc6ff87",
    // Cloud Messaging → Web Push certificate (public key) for reminders
    VapidKey: "BJvp3mBpibiUkdLTmcOe1xptqNRZtnR03Y8uhfDDx5f6oCRSCOer2jAiFwFnpcZtGAccrjRB4QOXtuFInn-i7GI"));
builder.Services.AddSingleton<ICloud, JsCloud>();
builder.Services.AddSingleton<CloudSync>();
builder.Services.AddSingleton<Reminders>();
#if DEBUG
// /dev/phone: a pretend Android phone, to see the phone's pages in the browser (null, so absent, until turned on)
builder.Services.AddTransient<IPhoneAlarms>(_ => SmallSteps.Web.Dev.DevPhone.On ? SmallSteps.Web.Dev.DevPhone.Alarms : null!);
builder.Services.AddTransient<IAppAbout>(_ => SmallSteps.Web.Dev.DevPhone.On ? SmallSteps.Web.Dev.DevPhone.About : null!);
#endif

await builder.Build().RunAsync();
