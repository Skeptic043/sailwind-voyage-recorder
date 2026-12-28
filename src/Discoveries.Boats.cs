using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace VoyageRecorder
{
    internal static partial class Discoveries
    {
        private const float PortBoatRadiusMetres = 250f;
        private const float IslandBoatRadiusMetres = 750f;
        private static readonly FieldInfo MooredToSpringField = AccessTools.Field(typeof(PickupableBoatMooringRope), "mooredToSpring");

        /// <summary>
        /// Boats moored at the given port/island or lying close offshore (for Ship Shuffle held boats and portless
        /// island holds). Excludes houses, the player's current boat, and locked/companion tenders.
        /// </summary>
        public static string[] BoatsAt(Port port, int island, bool includePurchased)
        {
            Transform playerBoat = Plugin.PlayerBoatRoot();
            Transform islandRoot = island > 0 ? RegisteredIsland(island) : null;
            if (port == null && islandRoot == null) return null;

            var found = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (PurchasableBoat boat in UnityEngine.Object.FindObjectsOfType<PurchasableBoat>())
            {
                if (boat == null || !boat.isActiveAndEnabled || boat.isHouse) continue;
                if (playerBoat != null && boat.transform == playerBoat) continue;
                if (!includePurchased && boat.isPurchased()) continue;
                string rawName = boat.gameObject.name;
                if (IsExcludedCompanionBoat(rawName)) continue;
                if (!IsBoatAt(boat, port, island, islandRoot)) continue;

                string clean = LogFormat.BoatName(rawName);
                if (clean.Length > 0 && seen.Add(clean)) found.Add(clean);
            }
            if (found.Count == 0) return null;
            found.Sort(StringComparer.OrdinalIgnoreCase);
            return found.ToArray();
        }

        internal static bool IsExcludedCompanionBoat(string rawName)
        {
            string s = (rawName ?? "").Trim();
            if (s.IndexOf("BOAT CUTTER (212)", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (s.IndexOf("jolly", StringComparison.OrdinalIgnoreCase) >= 0 && s.IndexOf("swan", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (s.IndexOf("jollyboat", StringComparison.OrdinalIgnoreCase) >= 0 || s.IndexOf("jolly boat", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (s.IndexOf("starling", StringComparison.OrdinalIgnoreCase) >= 0 && s.IndexOf("rowboat", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }

        private static bool IsBoatAt(PurchasableBoat boat, Port port, int island, Transform islandRoot)
        {
            bool tiedAnywhere = false;
            BoatMooringRopes ropes = boat.GetComponent<BoatMooringRopes>();
            if (ropes?.ropes != null)
            {
                foreach (PickupableBoatMooringRope rope in ropes.ropes)
                {
                    if (rope == null || !rope.IsMoored()) continue;
                    SpringJoint spring = MooredToSpringField?.GetValue(rope) as SpringJoint;
                    GPButtonDockMooring cleat = spring != null ? spring.GetComponentInParent<GPButtonDockMooring>() : null;
                    if (cleat == null) continue;
                    tiedAnywhere = true;
                    Port cleatPort = PortAtCleat(cleat);
                    if (port != null && cleatPort == port) return true;
                    if (island > 0)
                    {
                        IslandHorizon cleatIsland = cleat.GetComponentInParent<IslandHorizon>();
                        if (cleatIsland != null && cleatIsland.islandIndex == island && RegisteredIsland(island) == cleatIsland.transform)
                            return true;
                        if (cleatPort != null && IslandOf(cleatPort) == island) return true;
                    }
                }
            }
            // A boat actively tied to another island's dock shouldn't be claimed by proximity.
            if (tiedAnywhere) return false;
            if (port != null && Vector3.Distance(boat.transform.position, port.transform.position) <= PortBoatRadiusMetres) return true;
            if (islandRoot != null && Vector3.Distance(boat.transform.position, islandRoot.position) <= IslandBoatRadiusMetres) return true;
            return false;
        }
    }
}
