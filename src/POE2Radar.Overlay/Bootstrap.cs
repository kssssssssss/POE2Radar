using POE2Radar.Core;
using POE2Radar.Core.Game;

namespace POE2Radar.Overlay;

/// <summary>
/// Resolves the PoE2 GameState global-pointer slot via the "Game States" AOB pattern, validated
/// by confirming the full chain resolves to a real local player. Returns the slot address (the
/// thing the RIP-relative instruction points at); deref it each tick to get the live GameState.
/// </summary>
internal static class Bootstrap
{
    public static nint ResolveGameStateSlot(ProcessHandle process, MemoryReader reader)
    {
        if (AobPatterns.GameStateRefs.Length == 0)
        {
            Console.Error.WriteLine("No GameState AOB patterns committed.");
            return 0;
        }

        Console.WriteLine("Scanning for GameState via 'Game States' AOB pattern...");
        nint fallbackSlot = 0;
        foreach (var pattern in AobPatterns.GameStateRefs)
        {
            var slots = AobScanner.ScanForResolvedAddresses(process, reader, pattern).Distinct().ToList();
            foreach (var slot in slots)
            {
                var live = new Poe2Live(reader, slot);
                if (live.TryResolve(out _, out _, out var localPlayer))
                {
                    Console.WriteLine($"  GameState slot: 0x{slot:X16}  (LocalPlayer 0x{localPlayer:X16})");
                    return slot;
                }
            }

            // If a pattern matched uniquely and dereferences to a valid heap GameState object
            // (e.g. user is at login / character select / loading screen), accept it and wait in-game.
            if (fallbackSlot == 0 && slots.Count == 1 && LooksLikeGameStateSlot(reader, slots[0]))
                fallbackSlot = slots[0];
        }

        if (fallbackSlot != 0)
        {
            Console.WriteLine($"  GameState slot: 0x{fallbackSlot:X16}  (waiting to enter a zone...)");
            return fallbackSlot;
        }

        Console.Error.WriteLine("Pattern matched but no slot resolved to a valid GameState.");
        return 0;
    }

    private static bool LooksLikeGameStateSlot(MemoryReader reader, nint slot)
    {
        if (!reader.TryReadStruct<nint>(slot, out var gs)) return false;
        var u = (ulong)gs;
        if (u < 0x10000 || u > 0x7FFFFFFFFFFF) return false;
        if (!reader.TryReadStruct<nint>(gs + Poe2.GameState.CurrentStatePtr, out var first)) return false;
        var fu = (ulong)first;
        return fu >= 0x10000 && fu <= 0x7FFFFFFFFFFF;
    }
}
