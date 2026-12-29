using System;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace DockPost.Platform
{
    /// <summary>
    /// Se la connessione di adesso è a consumo secondo Windows: rete mobile, hotspot del telefono o una rete segnata
    /// "a consumo" nelle Impostazioni.
    /// </summary>
    [SupportedOSPlatform("windows")]
    internal static class NetworkCost
    {
        private const uint Fixed = 0x2, Variable = 0x4, OverLimit = 0x10000, Roaming = 0x40000;

        /// <summary>False anche quando Windows non risponde: senza saperlo la posta si scarica come sempre.</summary>
        public static bool IsMetered() => Read() is { } cost && Metered(cost);

        /// <summary>Il costo detto da Windows (NLM_CONNECTION_COST), o null se non risponde.</summary>
        internal static uint? Read()
        {
            object? manager = null;
            try
            {
                manager = new NetworkListManager();
                ((INetworkCostManager)manager).GetCost(out uint cost, IntPtr.Zero);
                return cost;
            }
            catch (Exception) { return null; }
            finally { if (manager != null) Marshal.ReleaseComObject(manager); }
        }

        internal static bool Metered(uint cost) => (cost & (Fixed | Variable | OverLimit | Roaming)) != 0;

        [ComImport, Guid("DCB00C01-570F-4A9B-8D69-199FDBA5723B")]
        private class NetworkListManager { }

        [ComImport, Guid("DCB00008-570F-4A9B-8D69-199FDBA5723B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface INetworkCostManager
        {
            void GetCost(out uint cost, IntPtr destination);
        }
    }
}
