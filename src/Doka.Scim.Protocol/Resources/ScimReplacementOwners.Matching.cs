namespace Doka.Scim.Protocol.Resources;

internal static partial class ScimReplacementOwners
{
    /// <summary>Holds one replacement's element arrays, owner keys and result while its groups are matched.</summary>
    /// <remarks>
    ///     WHY: A class, not a struct: lookups, groupings and predicates capture the matching state in lambdas, so
    ///     the state lived on the heap before it became a type of its own.
    /// </remarks>
    private sealed partial class Matching
    {
        private readonly ISet<int>? _ambiguousPrevious;
        private readonly ScimAttributeDefinition? _bucketField;
        private readonly ScimAttributeDefinition? _discriminator;
        private readonly ScimFilterEvaluator _evaluator;
        private readonly ScimAttributeDefinition[] _immutable;
        private readonly bool _inputOmitsReadOnly;
        private readonly ScimAttributeDefinition _list;
        private readonly JsonElement[] _next;
        private readonly JsonElement[] _old;
        private readonly int?[] _owners;
        private readonly ScimAttributeDefinition[] _protectedFields;
        private readonly ScimAttributeDefinition? _type;
        private readonly bool _unmatchedOnAmbiguity;
        private readonly ScimAttributeDefinition? _value;

        internal Matching(
            ScimAttributeDefinition list,
            JsonElement[] old,
            JsonElement[] next,
            int?[] owners,
            ScimFilterEvaluator evaluator,
            bool unmatchedOnAmbiguity,
            ISet<int>? ambiguousPrevious,
            bool inputOmitsReadOnly
        )
        {
            _list = list;
            _old = old;
            _next = next;
            _owners = owners;
            _evaluator = evaluator;
            _unmatchedOnAmbiguity = unmatchedOnAmbiguity;
            _ambiguousPrevious = ambiguousPrevious;
            _inputOmitsReadOnly = inputOmitsReadOnly;
            _type = OwnerKey(ScimAttributeNames.Type);
            _value = OwnerKey(ScimAttributeNames.Value);
            _protectedFields = list
                .SubAttributes
                .Where(f => f.Mutability is ScimMutability.Immutable or ScimMutability.ReadOnly)

                // WHY: The fluent chain stays an explicit materialization instead of a spread.
                // ReSharper disable once UseCollectionExpression
                .ToArray();

            _immutable = _protectedFields
                .Where(f => f.Mutability == ScimMutability.Immutable)

                // WHY: The fluent chain stays an explicit materialization instead of a spread.
                // ReSharper disable once UseCollectionExpression
                .ToArray();

            _discriminator = _immutable.FirstOrDefault(child => child is
            {
                Type: ScimAttributeType.Text,
                MultiValued: false,
                Name: not (ScimAttributeNames.Type or ScimAttributeNames.Value),
                RequiresProtectedStorage: false,
            });

            // WHY: A shared text key narrows the candidate set. SameOwnerKey still checks the entire keyless entry.
            _bucketField = _type;
            if (_type is null
                && _value is null
                && inputOmitsReadOnly)
            {
                _bucketField = list.SubAttributes.FirstOrDefault(child => child is
                {
                    Type: ScimAttributeType.Text,
                    MultiValued: false,
                    Mutability: not ScimMutability.ReadOnly,
                    IsPrivateInput: false,
                    RequiresProtectedStorage: false,
                    Name: not (ScimAttributeNames.UserName or ScimAttributeNames.Password),
                });
            }
        }

        internal void MatchAll()
        {
            var prior = Enumerable
                .Range(0, _old.Length)
                .ToLookup(i => Bucket(_old[i]));

            foreach (var group in Enumerable
                .Range(0, _next.Length)
                .GroupBy(i => Bucket(_next[i])))
            {
                MatchGroup(group, prior[group.Key]);
            }
        }

        private void MatchGroup(
            IEnumerable<int> group,
            IEnumerable<int> candidates
        )
        {
            // WHY: Lookup groups are materialized lists; counting and re-reading them repeats no upstream work,
            // and a copy would only add an allocation on the single-candidate path.
            // ReSharper disable PossibleMultipleEnumeration
            if (!candidates.Any())
            {
                return;
            }

            if (group.Count() == 1
                && candidates.Count() == 1)
            {
                var previous = candidates.First();
                var incoming = group.First();
                if (Compatible(previous, incoming))
                {
                    _owners[incoming] = previous;
                    return;
                }
            }

            var available = candidates.ToHashSet();

            var pending = group.ToHashSet();

            // ReSharper restore PossibleMultipleEnumeration
            MatchUniqueDiscriminators(available, pending);
            MatchByScore(available, pending);
        }

        private void MatchByScore(
            HashSet<int> available,
            HashSet<int> pending
        )
        {
            while (available.Count != 0
                && pending.Count != 0)
            {
                Dictionary<int, (int Score, int Index, bool Tied)> oldBest = [];
                Dictionary<int, (int Score, int Index, bool Tied)> newBest = [];
                var overlaps = RankPairs(available, pending, oldBest, newBest);
                if (AcceptMutualBest(available, pending, oldBest, newBest))
                {
                    continue;
                }

                if (!overlaps)
                {
                    return;
                }

                if (_unmatchedOnAmbiguity)
                {
                    RecordAmbiguous(available, pending);
                    return;
                }

                if (newBest.Count == 0)
                {
                    throw Ambiguous();
                }

                MatchInterchangeableOccurrences(available, pending);

                return;
            }
        }

        /// <summary>Ranks every same-key pair by score and returns whether any pair shares an owner key.</summary>
        private bool RankPairs(
            HashSet<int> available,
            HashSet<int> pending,
            Dictionary<int, (int Score, int Index, bool Tied)> oldBest,
            Dictionary<int, (int Score, int Index, bool Tied)> newBest
        )
        {
            var overlaps = false;
            foreach (var newIndex in pending)
            {
                foreach (var oldIndex in available)
                {
                    if (!SameOwnerKey(_old[oldIndex], _next[newIndex]))
                    {
                        continue;
                    }

                    overlaps = true;
                    var score = MatchScore(_old[oldIndex], _next[newIndex]);
                    if (score < 0)
                    {
                        continue;
                    }

                    Rank(newBest, newIndex, oldIndex, score);
                    Rank(oldBest, oldIndex, newIndex, score);
                }
            }

            return overlaps;
        }

        /// <summary>Links every untied mutual best pair and returns whether any pair was linked.</summary>
        private bool AcceptMutualBest(
            HashSet<int> available,
            HashSet<int> pending,
            Dictionary<int, (int Score, int Index, bool Tied)> oldBest,
            Dictionary<int, (int Score, int Index, bool Tied)> newBest
        )
        {
            var progress = false;
            foreach (var (newIndex, candidate) in newBest)
            {
                var reverse = oldBest[candidate.Index];
                if (candidate.Tied
                    || reverse.Tied
                    || reverse.Index != newIndex)
                {
                    continue;
                }

                _owners[newIndex] = candidate.Index;
                pending.Remove(newIndex);
                available.Remove(candidate.Index);
                progress = true;
            }

            return progress;
        }

        private void RecordAmbiguous(
            HashSet<int> available,
            HashSet<int> pending
        )
        {
            if (_ambiguousPrevious is null)
            {
                return;
            }

            foreach (var oldIndex in available)
            {
                if (pending.Any(i => SameOwnerKey(_old[oldIndex], _next[i])))
                {
                    _ambiguousPrevious.Add(oldIndex);
                }
            }
        }

        private void MatchUniqueDiscriminators(
            HashSet<int> available,
            HashSet<int> pending
        )
        {
            if (_discriminator is null
                || available.Count <= 1
                || pending.Count <= 1)
            {
                return;
            }

            var oldTags = available.ToLookup(i => TextKey(_discriminator, _old[i]));
            var newTags = pending.ToLookup(i => TextKey(_discriminator, _next[i]));
            if (oldTags.Contains(null)
                || newTags.Contains(null))
            {
                return;
            }

            foreach (var tag in newTags)
            {
                if (tag.Count() != 1
                    || oldTags[tag.Key]
                        .Count()
                    != 1)
                {
                    continue;
                }

                var newIndex = tag.First();
                var oldIndex = oldTags[tag.Key]
                    .First();

                if (!SameOwnerKey(_old[oldIndex], _next[newIndex])
                    || MatchScore(_old[oldIndex], _next[newIndex]) < 0)
                {
                    continue;
                }

                _owners[newIndex] = oldIndex;
                available.Remove(oldIndex);
                pending.Remove(newIndex);
            }
        }

        private void MatchInterchangeableOccurrences(
            HashSet<int> available,
            HashSet<int> pending
        )
        {
            // WHY: Public duplicates are interchangeable only when every possible transfer is identical.
            foreach (var newIndex in pending.ToArray())
            {
                if (!pending.Contains(newIndex))
                {
                    continue;
                }

                var candidates = available
                    .Where(oldIndex => Compatible(oldIndex, newIndex))
                    .ToArray();

                if (candidates.Length == 0)
                {
                    if (available.Any(oldIndex => SameOwnerKey(_old[oldIndex], _next[newIndex])))
                    {
                        throw Ambiguous();
                    }

                    continue;
                }

                var competing = pending
                    .Where(i => candidates.Any(oldIndex => Compatible(oldIndex, i)))
                    .ToArray();

                RejectDistinguishableOccurrences(available, candidates, competing);
                for (var index = 0; index < competing.Length; index++)
                {
                    var incoming = competing[index];
                    if (index < candidates.Length)
                    {
                        _owners[incoming] = candidates[index];
                        available.Remove(candidates[index]);
                    }

                    pending.Remove(incoming);
                }
            }
        }

        private void RejectDistinguishableOccurrences(
            HashSet<int> available,
            int[] candidates,
            int[] competing
        )
        {
            var first = _old[candidates[0]];
            var candidateSet = candidates.ToHashSet();
            if (!candidates.All(oldIndex => SameProtected(first, _old[oldIndex]))
                || competing.Any(i
                    => available.Any(oldIndex => Compatible(oldIndex, i) != candidateSet.Contains(oldIndex)))
                || (candidates.Length < competing.Length && !competing.All(i => SameProtected(first, _next[i]))))
            {
                throw Ambiguous();
            }
        }
    }
}
