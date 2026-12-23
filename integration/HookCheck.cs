using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using Iced.Intel;
using Il2CppInterop.Common;

// A registered patch proves only that a method exists. The native compiler may
// have inlined it, so the game never reaches the patched code. This developer
// check reads the loaded game image, lists who really calls each patched method
// and prints native calls made by the methods named in a local text file.
// Read only. It writes method names and numeric constants, nothing else.
internal static unsafe class HookCheck
{
    private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance |
                                     BindingFlags.Static | BindingFlags.DeclaredOnly;
    private static readonly string[] Images =
        { "Assembly-CSharp", "Il2CppFishNet.Runtime", "Il2Cppcom.rlabrecque.steamworks.net" };
    private static readonly Dictionary<long, List<string>> names = new();
    private static readonly Dictionary<long, List<long>> callers = new();
    private static long[] starts = Array.Empty<long>();

    internal static void Run(Action<string> log)
    {
        var clock = Stopwatch.StartNew();
        Index();
        Scan();
        log($"Hooks: indexed {starts.Length} native methods in {clock.Elapsed.TotalSeconds:F1}s.");
        foreach (var method in HarmonyLib.Harmony.GetAllPatchedMethods())
        {
            var info = HarmonyLib.Harmony.GetPatchInfo(method);
            if (!info.Prefixes.Concat(info.Postfixes).Any(p => p.PatchMethod.DeclaringType?.FullName == "MultiplayerFix.Mod")) continue;
            long address = Address(method);
            names.TryGetValue(address, out var same);
            var found = (callers.TryGetValue(address, out var list) ? list : new()).GroupBy(Owner)
                .Select(g => g.Count() == 1 ? g.Key : $"{g.Key} x{g.Count()}").ToArray();
            log($"Hooks: {Name(method)} | direct callers {found.Length}: {string.Join("; ", found.Take(8))}" +
                (same?.Count > 1 ? $" | SHARED CODE with {string.Join("; ", same.Where(n => n != Name(method)).Take(4))}" : ""));
        }
        var wanted = Path.Combine(MelonLoader.Utils.MelonEnvironment.UserDataDirectory, "HookCheck.txt");
        if (File.Exists(wanted))
            foreach (var line in File.ReadAllLines(wanted).Where(l => l.Contains('|')))
                Describe(line.Split('|')[0], line.Split('|')[1], log);
        names.Clear();
        callers.Clear();
        starts = Array.Empty<long>();
    }

    private static IEnumerable<Type> Types() => AppDomain.CurrentDomain.GetAssemblies()
        .Where(a => Images.Contains(a.GetName().Name)).SelectMany(a =>
        {
            try { return a.GetTypes(); }
            catch (ReflectionTypeLoadException e) { return e.Types.OfType<Type>(); }
        }).Where(t => !t.ContainsGenericParameters && !t.IsInterface);

    private static string Name(MethodBase method) => $"{method.DeclaringType!.FullName}.{method.Name}";

    private static long Address(MethodBase method)
    {
        try
        {
            var field = Il2CppInteropUtils.GetIl2CppMethodInfoPointerFieldForGeneratedMethod(method);
            var info = field == null ? IntPtr.Zero : (IntPtr)field.GetValue(null)!;
            return info == IntPtr.Zero ? 0 : *(long*)info;
        }
        catch { return 0; }
    }

    private static void Index()
    {
        foreach (var type in Types())
        {
            try { RuntimeHelpers.RunClassConstructor(type.TypeHandle); } catch { continue; }
            foreach (var method in type.GetMethods(All))
            {
                long address = Address(method);
                if (address == 0) continue;
                if (!names.TryGetValue(address, out var list)) names[address] = list = new();
                list.Add(Name(method));
            }
        }
        starts = names.Keys.OrderBy(a => a).ToArray();
    }

    // Walk the executable sections of the loaded image for direct calls and tail jumps.
    private static void Scan()
    {
        var image = Process.GetCurrentProcess().Modules.Cast<ProcessModule>().First(m => m.ModuleName == "GameAssembly.dll");
        byte* start = (byte*)image.BaseAddress;
        byte* header = start + *(int*)(start + 0x3c);
        int sections = *(ushort*)(header + 6), optional = *(ushort*)(header + 20);
        for (int i = 0; i < sections; i++)
        {
            byte* section = header + 24 + optional + 40 * i;
            if ((*(uint*)(section + 36) & 0x20000000) == 0) continue;
            byte* code = start + *(uint*)(section + 12), end = code + *(uint*)(section + 8) - 5;
            for (; code < end; code++)
            {
                if (*code is not (0xE8 or 0xE9)) continue;
                long target = (long)code + 5 + *(int*)(code + 1);
                if (!names.ContainsKey(target)) continue;
                if (!callers.TryGetValue(target, out var list)) callers[target] = list = new();
                list.Add((long)code);
            }
        }
    }

    // Methods outside the indexed images have no name, so a large gap means unknown.
    private static string Owner(long address)
    {
        int index = Array.BinarySearch(starts, address);
        if (index < 0) index = ~index - 1;
        if (index < 0 || address - starts[index] > 30000) return "unknown";
        return names[starts[index]][0];
    }

    private static void Describe(string typeName, string pattern, Action<string> log)
    {
        foreach (var type in Types().Where(t => t.FullName!.Contains(typeName, StringComparison.Ordinal)))
        {
            foreach (var property in type.GetProperties(All).Where(p => p.Name == pattern && p.PropertyType.IsPrimitive && p.GetMethod?.IsStatic == true))
                log($"Constant: {type.FullName}.{pattern} = {property.GetValue(null)}");
            foreach (var method in type.GetMethods(All).Where(m => m.Name.Contains(pattern, StringComparison.Ordinal)))
            {
                long address = Address(method);
                if (address == 0) continue;
                int index = Array.BinarySearch(starts, address);
                long end = index + 1 < starts.Length ? Math.Min(starts[index + 1], address + 12000) : address + 4000;
                var from = callers.TryGetValue(address, out var list) ? string.Join("; ", list.Select(Owner).Distinct().Take(6)) : "none";
                log($"Code: {Name(method)} ({end - address} bytes) <- {from}");
                Calls(address, end, log);
            }
        }
    }

    private static void Calls(long address, long end, Action<string> log)
    {
        var decoder = Iced.Intel.Decoder.Create(64, new Reader((byte*)address, (int)(end - address)));
        decoder.IP = (ulong)address;
        var line = new List<string>();
        while (decoder.IP < (ulong)end && line.Count < 120)
        {
            var code = decoder.Decode();
            if (code.IsInvalid || code.Mnemonic == Mnemonic.Int3) break;
            bool leaves = code.IsJmpNear && ((long)code.NearBranchTarget < address || (long)code.NearBranchTarget >= end);
            if ((code.IsCallNear || leaves) && names.TryGetValue((long)code.NearBranchTarget, out var target))
                line.Add(target[0].Split('.').Last() + (target.Count > 1 ? "*" : ""));
            else if (code.IsIPRelativeMemoryOperand && code.Mnemonic is Mnemonic.Movss or Mnemonic.Comiss or Mnemonic.Mulss or Mnemonic.Divss or Mnemonic.Addss)
                line.Add($"{code.Mnemonic} {*(float*)code.IPRelativeMemoryAddress}");
            else if (code.OpCount == 2 && code.Mnemonic is Mnemonic.Cmp or Mnemonic.Mov or Mnemonic.Imul &&
                code.Op1Kind is OpKind.Immediate32 or OpKind.Immediate8to32 && code.Immediate32 is > 3 and < 100_000_000)
                line.Add($"{code.Mnemonic} {code.Immediate32}");
        }
        log("   " + string.Join(", ", line));
    }

    private sealed class Reader : CodeReader
    {
        private byte* next;
        private int left;
        internal Reader(byte* start, int count) { next = start; left = count; }
        public override int ReadByte() => left-- > 0 ? *next++ : -1;
    }
}
