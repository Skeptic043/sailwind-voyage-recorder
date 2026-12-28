using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using SailwindVirtualCrew.Api;

namespace VoyageRecorder
{
    /// <summary>
    /// The navigator's readings and dead reckoning from Virtual Crew's API. The only code that uses its types, so
    /// Voyage Recorder loads without Virtual Crew. Keep them out of fields, and out of lambdas and static handlers,
    /// which the compiler caches in fields: a type with such a field can't load without Virtual Crew.
    /// </summary>
    internal sealed class CrewNavigatorLink
    {
        private readonly Action<NavigatorFix> onFix;
        private readonly Action<ReckoningLeg> onLeg;
        private bool hasSessions;

        public CrewNavigatorLink(Action<NavigatorFix> onFix, Action<ReckoningLeg> onLeg)
        {
            this.onFix = onFix;
            this.onLeg = onLeg;
        }

        /// <summary>False when Virtual Crew's API is from before readings had their error (1.1, Virtual Crew 0.4.1).</summary>
        public bool Connect()
        {
            if (VirtualCrewApi.ApiVersion < new Version(1, 1)) return false;
            hasSessions = VirtualCrewApi.ApiVersion >= new Version(1, 2);
            VirtualCrewApi.Ready += Subscribe;
            return true;
        }

        private void Subscribe()
        {
            VirtualCrewApi.Events.Subscribe<CrewNavigatorReading>(OnReading);
            VirtualCrewApi.Events.Subscribe<CrewNavigatorRecordsChanged>(OnRecordsChanged);
        }

        private void OnReading(CrewNavigatorReading reading)
        {
            NavigatorFix? fix = hasSessions ? FixV12(reading) : Fix(reading);
            if (!fix.HasValue) return;
            NavigatorFix named = fix.Value;
            foreach (CrewMemberInfo member in VirtualCrewApi.Crew.Aboard())
                if (member.Id == reading.CrewId) named.Navigator = member.Name;
            onFix(named);
        }

        private void OnRecordsChanged(CrewNavigatorRecordsChanged change)
        {
            if (change.Change != NavigatorRecordChange.ReckoningLeg) return;
            foreach (NavigatorReckoningChain chain in CrewNavigator.Reckoning())
            {
                if (chain.Id != change.ChainId) continue;
                ReckoningLeg? leg = LatestLeg(chain);
                if (leg.HasValue) onLeg(leg.Value);
            }
        }

        // Null for a failed reading, or a chip log's, which gives no position.
        internal static NavigatorFix? Fix(CrewNavigatorReading reading)
        {
            if (reading.Failed || (!reading.HasLatitude && !reading.HasLongitude)) return null;
            return new NavigatorFix
            {
                Tool = LogFormat.ToolName(reading.Instrument.ToString()),
                Lat = reading.HasLatitude ? LogFormat.QuarterDegree(reading.Latitude) : (double?)null,
                Lon = reading.HasLongitude ? LogFormat.QuarterDegree(reading.Longitude) : (double?)null,
                Error = reading.ErrorDegrees
            };
        }

        // API 1.2 (Virtual Crew 0.4.2+): combined 3-hour sight sessions and custom mod instrument names.
        // Kept out of Fix() so Virtual Crew 0.4.1 never JITs missing 1.2 properties.
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static NavigatorFix? FixV12(CrewNavigatorReading reading)
        {
            if (reading.Failed) return null;
            string tool = LogFormat.ToolName(!string.IsNullOrEmpty(reading.InstrumentName)
                ? reading.InstrumentName
                : reading.Instrument.ToString());
            if (!string.IsNullOrEmpty(reading.SessionLabel))
            {
                if (!reading.SessionHasLatitude && !reading.SessionHasLongitude) return null;
                return new NavigatorFix
                {
                    Tool = tool,
                    Session = reading.SessionLabel,
                    Lat = reading.SessionHasLatitude ? reading.SessionLatitude : (double?)null,
                    Lon = reading.SessionHasLongitude ? reading.SessionLongitude : (double?)null,
                    Error = reading.SessionErrorDegrees
                };
            }
            if (!reading.HasLatitude && !reading.HasLongitude) return null;
            return new NavigatorFix
            {
                Tool = tool,
                Lat = reading.HasLatitude ? LogFormat.QuarterDegree(reading.Latitude) : (double?)null,
                Lon = reading.HasLongitude ? LogFormat.QuarterDegree(reading.Longitude) : (double?)null,
                Error = reading.ErrorDegrees
            };
        }

        // Each chip log reading adds one leg, from where the leg before it ended. Null when the reckoning began
        // somewhere the navigator has no position for, such as an uncharted island.
        internal static ReckoningLeg? LatestLeg(NavigatorReckoningChain chain)
        {
            IReadOnlyList<NavigatorReckoningLeg> legs = chain.Legs;
            if (!chain.HasStartPosition || legs.Count == 0) return null;
            NavigatorReckoningLeg leg = legs[legs.Count - 1];
            NavigatorReckoningLeg before = legs.Count > 1 ? legs[legs.Count - 2] : null;
            return new ReckoningLeg
            {
                FromLat = before != null ? before.EndLatitude : chain.StartLatitude,
                FromLon = before != null ? before.EndLongitude : chain.StartLongitude,
                Lat = leg.EndLatitude,
                Lon = leg.EndLongitude,
                Heading = leg.HeadingDegrees,
                Knots = leg.Knots,
                Hours = leg.To.Value - leg.From.Value,
                Error = chain.ErrorDegrees,
                Navigator = leg.Navigator
            };
        }
    }
}
