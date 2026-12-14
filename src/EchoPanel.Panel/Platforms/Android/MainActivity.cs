using Android.App;
using Android.Content.PM;
using Android.OS;
using Android.Views;
using AndroidX.Core.View;

namespace EchoPanel.Panel;

// Landscape, full screen and kept awake: the Show is a wall panel, not a phone.
// It is also a HOME activity, so it can be the Show's launcher and come up on boot.
// The fixed Name keeps the component stable for `cmd package set-home-activity`.
[Activity(Name = "com.mikehole.echopanel.MainActivity", Theme = "@style/Maui.SplashTheme", MainLauncher = true,
    LaunchMode = LaunchMode.SingleTask, ScreenOrientation = ScreenOrientation.SensorLandscape,
    ConfigurationChanges = ConfigChanges.ScreenSize | ConfigChanges.Orientation | ConfigChanges.UiMode | ConfigChanges.ScreenLayout | ConfigChanges.SmallestScreenSize | ConfigChanges.Density)]
[IntentFilter(new[] { Android.Content.Intent.ActionMain },
    Categories = new[] { Android.Content.Intent.CategoryHome, Android.Content.Intent.CategoryDefault })]
public class MainActivity : MauiAppCompatActivity
{
    // As the home screen there is nothing behind it to go back to.
#pragma warning disable CS0672, CA1422
    public override void OnBackPressed() { }
#pragma warning restore CS0672, CA1422

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        Window?.AddFlags(WindowManagerFlags.KeepScreenOn);
        HideSystemBars();
        TestSound.From(Intent);
        PairRequests.From(Intent);
    }

    protected override void OnNewIntent(Android.Content.Intent? intent)
    {
        base.OnNewIntent(intent);
        TestSound.From(intent);
        PairRequests.From(intent);
    }

    public override void OnWindowFocusChanged(bool hasFocus)
    {
        base.OnWindowFocusChanged(hasFocus);
        if (hasFocus) HideSystemBars();
    }

    // MAUI swaps the splash theme for the app's and sets its content after OnCreate, which can bring
    // the bars back; hide them again once the window is up, and again a moment later.
    protected override void OnPostResume()
    {
        base.OnPostResume();
        HideSystemBars();
        Window?.DecorView.PostDelayed(HideSystemBars, 800);
    }

    void HideSystemBars()
    {
        if (Window is null || IsFinishing) return;
        WindowCompat.SetDecorFitsSystemWindows(Window, false);
        var controller = WindowCompat.GetInsetsController(Window, Window.DecorView);
        if (controller is null) return;
        controller.Hide(WindowInsetsCompat.Type.SystemBars());
        controller.SystemBarsBehavior = WindowInsetsControllerCompat.BehaviorShowTransientBarsBySwipe;
    }
}
