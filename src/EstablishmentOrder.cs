//  Optional order of the establishment mechanisms at a site (Reproduction.Reproduce).
//  Written as groups in priority order: commas separate groups, colons join mechanisms that
//  may co-occur, e.g. "planting,resprout:seed". If any mechanism in a group establishes a
//  cohort on a site, the later groups are not tried there that timestep. Without an order,
//  Reproduce keeps its default: planting, then serotiny, then resprout, then seed, each
//  blocking the rest.

using System;
using System.Collections.Generic;
using System.Linq;

namespace Landis.Library.Succession
{
    public enum EstablishmentSource { Planting, Serotiny, Resprout, Seed }

    public class EstablishmentOrder
    {
        /// <summary>The default order, each mechanism blocking the later ones.</summary>
        public static readonly EstablishmentSource[] DefaultOrder =
            { EstablishmentSource.Planting, EstablishmentSource.Serotiny, EstablishmentSource.Resprout, EstablishmentSource.Seed };

        private readonly List<EstablishmentSource[]> groups;

        /// <summary>Groups in priority order.</summary>
        public IReadOnlyList<EstablishmentSource[]> Groups { get { return groups; } }

        /// <summary>Mechanisms the text left out, added in their default places.</summary>
        public IReadOnlyList<EstablishmentSource> Added { get; private set; }

        private EstablishmentOrder(List<EstablishmentSource[]> groups, List<EstablishmentSource> added)
        {
            this.groups = groups;
            Added = added;
        }

        /// <summary>
        /// Parses e.g. "planting,resprout:seed" (case-insensitive; "plant", "sprout" and "seeding"
        /// are also accepted). A mechanism left out becomes a group of its own, placed just before
        /// the first group holding a mechanism that comes after it in the default order (planting,
        /// serotiny, resprout, seed), or at the end; so it keeps its default blocking.
        /// </summary>
        public static EstablishmentOrder Parse(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
                throw new FormatException("EstablishmentSource is empty");
            var groups = new List<EstablishmentSource[]>();
            var seen = new HashSet<EstablishmentSource>();
            foreach (string groupText in text.Split(','))
            {
                var group = new List<EstablishmentSource>();
                foreach (string token in groupText.Split(':'))
                {
                    string name = token.Trim();
                    if (name.Length == 0)
                        throw new FormatException(string.Format("EstablishmentSource \"{0}\": empty entry (check the commas and colons)", text));
                    EstablishmentSource source = ParseName(name, text);
                    if (!seen.Add(source))
                        throw new FormatException(string.Format("EstablishmentSource \"{0}\": {1} is listed more than once", text, Name(source)));
                    group.Add(source);
                }
                groups.Add(group.ToArray());
            }

            var added = new List<EstablishmentSource>();
            foreach (EstablishmentSource missing in DefaultOrder.Where(s => !seen.Contains(s)))
            {
                int rank = Array.IndexOf(DefaultOrder, missing);
                int at = groups.FindIndex(g => g.Any(s => Array.IndexOf(DefaultOrder, s) > rank));
                if (at < 0)
                    at = groups.Count;
                groups.Insert(at, new[] { missing });
                added.Add(missing);
            }
            return new EstablishmentOrder(groups, added);
        }

        private static EstablishmentSource ParseName(string name, string text)
        {
            switch (name.ToLowerInvariant())
            {
                case "planting": case "plant": return EstablishmentSource.Planting;
                case "serotiny": return EstablishmentSource.Serotiny;
                case "resprout": case "resprouting": case "sprout": return EstablishmentSource.Resprout;
                case "seed": case "seeding": return EstablishmentSource.Seed;
            }
            throw new FormatException(string.Format("EstablishmentSource \"{0}\": \"{1}\" is not planting, serotiny, resprout or seed", text, name));
        }

        public static string Name(EstablishmentSource source)
        {
            return source.ToString().ToLowerInvariant();
        }

        public override string ToString()
        {
            return string.Join(",", groups.Select(g => string.Join(":", g.Select(Name))));
        }
    }
}
