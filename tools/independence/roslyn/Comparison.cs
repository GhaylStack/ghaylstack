namespace SourceAudit;

internal sealed record Reference(string Commit, string Path, string Blob);
internal sealed record Match(Reference Reference, double LexicalDice, double TreeDice,
    double? OperationDice, double WeightedDice, int Tokens, int BoundApis, int InvalidOperations);
internal sealed record Clone(int Line, int Tokens, Reference Reference, int ReferenceLine, string Alpha,
    int DistinctOrigins, int MatchedOccurrences, int SemanticVariants, int RevisionPaths);
internal sealed record Result(Fingerprint File, string Signal, Match? Best, List<Clone> Clones);

internal sealed class Comparison
{
    private sealed class InvertedIndex
    {
        // Posting lists store a file once per unique n-gram.
        private readonly Dictionary<ulong, int> heads = [];
        private readonly List<(int File, int Next)> links = [];

        public void Add(int id, ulong[] grams)
        {
            foreach (ulong gram in grams)
            {
                links.Add((id, heads.GetValueOrDefault(gram, -1)));
                heads[gram] = links.Count - 1;
            }
        }

        public int[] Intersections(ulong[] grams, int count)
        {
            var hits = new int[count];
            foreach (ulong gram in grams)
            {
                for (int cursor = heads.GetValueOrDefault(gram, -1); cursor >= 0; cursor = links[cursor].Next)
                    hits[links[cursor].File]++;
            }
            return hits;
        }
    }

    private readonly HashSet<(string, string?)> seen = [];
    private readonly List<Features> corpus = [];
    private readonly Dictionary<string, Origins> bodies = [];
    private readonly InvertedIndex tokens = new(), trees = new(), ops = new();
    public int DistinctReferences => corpus.Count;

    // Identical source can be compiled against different dependencies. Keep all
    // witnesses even when the retrieval index needs only one semantic signature.
    private sealed class Origins(Reference first, int firstLine)
    {
        private readonly HashSet<(string Blob, int Line)> locations = [];
        private readonly HashSet<(string Commit, string Path, int Index)> occurrences = [];
        private readonly HashSet<(string Sha256, string? Operations)> variants = [];
        private readonly HashSet<(string Commit, string Path)> paths = [];

        public void Record(Fingerprint file, Body body, int index)
        {
            locations.Add((file.Blob, body.FirstLine));
            occurrences.Add((file.Commit, file.Path, index));
            variants.Add((file.Sha256, file.Operations));
            paths.Add((file.Commit, file.Path));
        }

        public Clone Describe(Body target) => new(target.FirstLine, target.Tokens, first, firstLine,
            target.Alpha, locations.Count, occurrences.Count, variants.Count, paths.Count);
    }

    public void Add(Features reference)
    {
        var file = reference.File;
        for (int index = 0; index < file.Bodies.Count; index++)
        {
            var body = file.Bodies[index];
            if (!bodies.TryGetValue(body.Alpha, out var origins))
                bodies.Add(body.Alpha, origins = new Origins(new Reference(file.Commit, file.Path, file.Blob), body.FirstLine));
            origins.Record(file, body, index);
        }
        // Retain semantic variants even when the same source appears in two revisions.
        if (!seen.Add((file.Sha256, file.Operations))) return;
        int id = corpus.Count;
        corpus.Add(reference);
        tokens.Add(id, reference.Lexical);
        trees.Add(id, reference.Structure);
        ops.Add(id, reference.Semantics);
    }

    private Reference At(int id)
    {
        var file = corpus[id].File;
        return new(file.Commit, file.Path, file.Blob);
    }

    public Result Find(Features target)
    {
        if (corpus.Count == 0) throw new InvalidOperationException("A reference corpus is required.");
        var x = target.File;
        List<Clone> clones = [];
        foreach (var body in x.Bodies)
        {
            if (!bodies.TryGetValue(body.Alpha, out var origins)) continue;
            clones.Add(origins.Describe(body));
        }

        int[] lexical = tokens.Intersections(target.Lexical, corpus.Count);
        int[] structural = trees.Intersections(target.Structure, corpus.Count);
        int[] semantic = ops.Intersections(target.Semantics, corpus.Count);
        int bestTier = 0;
        double bestScore = 0;
        Match? best = null;
        string signal = clones.Count > 0 ? "BODY" : "UNVERIFIED";

        for (int id = 0; id < corpus.Count; id++)
        {
            var other = corpus[id];
            var y = other.File;
            int tier = x.Sha256 == y.Sha256 ? 5
                : x.TokenCount > 0 && x.Tokens == y.Tokens ? 4
                : x.TokenCount > 0 && x.Alpha == y.Alpha ? 3
                : x.TokenCount > 0 && x.Tree == y.Tree ? 2 : 0;
            if (tier < bestTier) continue;
            if (tier == 0 && lexical[id] == 0 && structural[id] == 0 && semantic[id] == 0) continue;

            double l = Dice(lexical[id], target.Lexical, other.Lexical);
            double s = Dice(structural[id], target.Structure, other.Structure);
            double? o = Usable(target) && Usable(other) ? Dice(semantic[id], target.Semantics, other.Semantics) : null;
            double score = o.HasValue ? 0.4 * (l + s) + 0.2 * o.Value : 0.5 * (l + s);
            if (tier == bestTier && score <= bestScore) continue;
            bestTier = tier;
            bestScore = score;
            best = new Match(At(id), Round(l), Round(s), o.HasValue ? Round(o.Value) : null, Round(score),
                y.TokenCount, y.BoundApis, y.InvalidOperations);
        }

        signal = bestTier switch
        {
            5 => "BYTES",
            4 => "TOKENS",
            3 => "ALPHA",
            2 => "TREE",
            _ when bestScore >= 0.65 && x.TokenCount >= 60 && best?.Tokens >= 60 => "NEAR",
            _ => signal
        };
        return new Result(x, signal, best, clones);
    }

    private static bool Usable(Features set) => set.Semantics.Length > 0 && set.File.BoundApis > 0
        && 3 * set.File.InvalidOperations <= set.File.OperationCount;

    private static double Round(double value) => Math.Round(value, 6);
    private static double Dice(int intersection, ulong[] x, ulong[] y)
        => x.Length + y.Length == 0 ? 0 : 2.0 * intersection / (x.Length + y.Length);
}
