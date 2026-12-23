using System.Reflection;
using System.Runtime.InteropServices;

// Flat C API of Valve's open-source GameNetworkingSockets. Values come from steamnetworkingtypes.h.
internal static class Native
{
    private const string Library = "GameNetworkingSockets";
    internal const int SendBufferSize = 9, SendRateMin = 10, SendRateMax = 11, TimeoutConnected = 25;
    internal const int FakeLossSend = 2, FakeLagSend = 4;
    internal const int Connected = 3;

    internal static IntPtr Sockets { get; private set; }
    internal static IntPtr Utils { get; private set; }

    internal static void Load(string path)
    {
        NativeLibrary.SetDllImportResolver(Assembly.GetExecutingAssembly(),
            (name, _, _) => name == Library ? NativeLibrary.Load(path) : IntPtr.Zero);
        if (!GameNetworkingSockets_Init(IntPtr.Zero, new byte[1024])) throw new InvalidOperationException("Library init failed");
        Sockets = SteamAPI_SteamNetworkingSockets_v009();
        Utils = SteamAPI_SteamNetworkingUtils_v003();
    }

    internal static void Require(bool ok, string what)
    {
        if (!ok) throw new InvalidOperationException(what + " failed");
    }

    [DllImport(Library)] [return: MarshalAs(UnmanagedType.I1)]
    private static extern bool GameNetworkingSockets_Init(IntPtr identity, byte[] error);
    [DllImport(Library)] private static extern IntPtr SteamAPI_SteamNetworkingSockets_v009();
    [DllImport(Library)] private static extern IntPtr SteamAPI_SteamNetworkingUtils_v003();

    [DllImport(Library, EntryPoint = "SteamAPI_ISteamNetworkingUtils_SetGlobalConfigValueInt32")]
    [return: MarshalAs(UnmanagedType.I1)]
    internal static extern bool SetGlobal(IntPtr self, int key, int value);
    [DllImport(Library, EntryPoint = "SteamAPI_ISteamNetworkingUtils_SetGlobalConfigValueFloat")]
    [return: MarshalAs(UnmanagedType.I1)]
    internal static extern bool SetGlobal(IntPtr self, int key, float value);
    [DllImport(Library, EntryPoint = "SteamAPI_ISteamNetworkingUtils_SetConnectionConfigValueInt32")]
    [return: MarshalAs(UnmanagedType.I1)]
    internal static extern bool SetConnection(IntPtr self, uint connection, int key, int value);

    [DllImport(Library, EntryPoint = "SteamAPI_ISteamNetworkingSockets_CreateSocketPair")]
    [return: MarshalAs(UnmanagedType.I1)]
    internal static extern bool CreatePair(IntPtr self, out uint first, out uint second,
        [MarshalAs(UnmanagedType.I1)] bool networkLoopback, IntPtr firstIdentity, IntPtr secondIdentity);
    [DllImport(Library, EntryPoint = "SteamAPI_ISteamNetworkingSockets_SendMessageToConnection")]
    internal static extern int Send(IntPtr self, uint connection, byte[] data, uint length, int flags, out long number);
    [DllImport(Library, EntryPoint = "SteamAPI_ISteamNetworkingSockets_ReceiveMessagesOnConnection")]
    internal static extern int Receive(IntPtr self, uint connection, [Out] IntPtr[] messages, int count);
    [DllImport(Library, EntryPoint = "SteamAPI_SteamNetworkingMessage_t_Release")]
    internal static extern void Release(IntPtr message);
    [DllImport(Library, EntryPoint = "SteamAPI_ISteamNetworkingSockets_GetConnectionRealTimeStatus")]
    internal static extern int Status(IntPtr self, uint connection, [Out] int[] status, int lanes, IntPtr laneStatus);
    [DllImport(Library, EntryPoint = "SteamAPI_ISteamNetworkingSockets_CloseConnection")]
    [return: MarshalAs(UnmanagedType.I1)]
    internal static extern bool Close(IntPtr self, uint connection, int reason, IntPtr debug,
        [MarshalAs(UnmanagedType.I1)] bool linger);
}
