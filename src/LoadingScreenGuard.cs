using System.Reflection;

namespace MultiplayerFix;

public sealed partial class Mod
{
    private static object? loadManager, screen;
    private static PropertyInfo? localPlayer;
    private static MethodInfo? closeScreen;
    private static bool screenGuard, receivedDone, loaded;
    private static double checkAt, giveUp, explainAt;
    private static readonly ScreenGate gate = new();

    private void EnableScreenGuard()
    {
        try
        {
            const string type = "ScheduleOne.UI.LoadingScreen";
            closeScreen = Resolve(type, "Close", 0);
            localPlayer = closeScreen.DeclaringType!.Assembly
                .GetType("Il2CppScheduleOne.PlayerScripts.Player", true)!
                .GetProperty("Local", BindingFlags.Static | BindingFlags.Public);
            if (localPlayer == null || closeScreen.ReturnType != typeof(void))
                throw new MissingMemberException();
            screenGuard = Hook(type, "Open", 1, nameof(Opened), first: typeof(bool)) &&
                Hook(type, "Close", 0, nameof(Closed));
        }
        catch { Warn("Skipped loading screen guard: incompatible game bindings."); }
    }

    private static void Opened(object __instance, bool __0)
    {
        if (receivedDone || (loadManager != null && screen != null)) ResetScreenCheck();
        screen = __0 ? null : __instance;
        gate.Reset();
    }

    private static void Closed()
    {
        ResetScreenCheck();
    }

    private static void BeginScreenCheck(object manager)
    {
        loadManager = manager;
        loaded = receivedDone = false;
        gate.Reset();
    }

    private static void ResetScreenCheck()
    {
        loadManager = screen = null;
        loaded = receivedDone = false;
        gate.Reset();
    }

    private static void MarkReplicationDone()
    {
        if (loadManager == null || receivedDone) return;
        receivedDone = true;
        checkAt = Now;
        explainAt = Now + 20;
        giveUp = Now + 90;
        if (screenGuard && !loaded) report?.Stage(Local, "WaitingForWorld");
        if (!screenGuard || screen == null) ResetScreenCheck();
    }

    private static void WorldReady()
    {
        if (loadManager != null) loaded = true;
    }

    private static void CheckScreen()
    {
        if (!screenGuard || !receivedDone || loadManager == null || Now < checkAt) return;
        checkAt = Now + 0.5;
        if (Now >= giveUp)
        {
            if (screen != null) report?.Note("SCREEN", $"90s limit reached. {gate.Status}. Left screen untouched.");
            ResetScreenCheck();
            return;
        }
        if (screen == null)
        {
            if (loaded) ResetScreenCheck();
            return;
        }
        try
        {
            var player = localPlayer!.GetValue(null);
            var view = screen;
            bool ready = gate.Poll(Now, receivedDone, Flag(loadManager, "IsGameLoaded"),
                Flag(loadManager, "IsLoading"), Flag(loadManager, "IsInGameScene"),
                player != null && Flag(player, "IsLocalPlayer") && Flag(player, "IsSpawned") &&
                Flag(player, "PlayerLoaded"), Flag(view, "IsOpen"), Flag(view, "isLoadingTutorial"));
            if (!ready)
            {
                if (Now >= explainAt)
                {
                    report?.Note("SCREEN", $"Still waiting after replication. {gate.Status}.");
                    explainAt = double.PositiveInfinity;
                }
                return;
            }
            ResetScreenCheck();
            closeScreen!.Invoke(view, null);
            report?.Note("SCREEN", "Requested normal loading screen close after 5s of confirmed world and player readiness.");
            report?.End(Local, "World and player readiness confirmed.", JoinLog.Outcome.Completed);
        }
        catch
        {
            ResetScreenCheck();
            Warn("Loading screen check failed. No further close attempts for this join.");
        }
    }
}
