using KinoMatch.Web.Domain;

namespace KinoMatch.Web.Services;

public record PairScore(int A, int B, int Percent, int Common, int SharedLikes, int SharedSupers);

public static class StatsService
{
    public static MovieScore[] Rank(IEnumerable<MovieCard> movies, IReadOnlyCollection<Decision> decisions)
    {
        var votes = decisions.Where(d => d.Positive).ToLookup(d => d.MovieId);
        var dislikes = decisions.Where(d => d.Kind == "Dislike").ToLookup(d => d.MovieId);
        // Равные очки: больше суперлайков → меньше дизлайков → быстрее лайкали (среднее время решения) → порядок в колоде
        double speed(int id) => votes[id].Select(d => d.Milliseconds ?? int.MaxValue).DefaultIfEmpty(int.MaxValue).Average();
        return movies.Select(m => new MovieScore(m.Id, m.Color, m.Poster, votes[m.Id].Count(), votes[m.Id].Count(d => d.Kind == "Super")))
            .OrderByDescending(m => m.Points).ThenByDescending(m => m.Supers)
            .ThenBy(m => dislikes[m.Id].Count()).ThenBy(m => speed(m.Id)).ToArray();
    }

    public static List<PairScore> Pairs(IReadOnlyList<Participant> people, IReadOnlyCollection<Decision> decisions, int minCommon = 3)
    {
        var byPlayer = decisions.Where(d => d.Kind != "Skip").ToLookup(d => d.PlayerId);
        var pairs = new List<PairScore>();
        for (var i = 0; i < people.Count; i++)
        for (var j = i + 1; j < people.Count; j++)
        {
            var common = byPlayer[people[i].Id].Join(byPlayer[people[j].Id], a => a.MovieId, b => b.MovieId, (a, b) => (a, b)).ToArray();
            if (common.Length < minCommon) continue;
            var sharedLikes = common.Count(p => p.a.Positive && p.b.Positive);
            var sharedSupers = common.Count(p => p.a.Kind == "Super" && p.b.Kind == "Super");
            var union = common.Count(p => p.a.Positive || p.b.Positive);
            var agreement = (double)common.Count(p => p.a.Positive == p.b.Positive) / common.Length;
            var jaccard = union == 0 ? agreement : (double)sharedLikes / union;
            var percent = (int)Math.Round(100 * Math.Min(1, (agreement + jaccard) / 2 + .05 * sharedSupers));
            pairs.Add(new(people[i].Id, people[j].Id, percent, common.Length, sharedLikes, sharedSupers));
        }
        return pairs.OrderByDescending(p => p.Percent).ThenByDescending(p => p.SharedSupers)
            .ThenByDescending(p => p.SharedLikes).ToList();
    }

    public static object Taste(IReadOnlyList<Participant> people, IReadOnlyList<MovieCard> deck, IReadOnlyCollection<Decision> decisions)
    {
        string[] axes = ["pop", "era", "len"];
        double[][] raw = deck.Select(m => new[] { (double)m.Popularity, (double)m.Year, (double)(m.DurationMin ?? 110) }).ToArray();
        var normalized = axes.Select((_, axis) =>
        {
            if (raw.Length == 0) return Array.Empty<double>();
            var min = raw.Min(m => m[axis]);
            var max = raw.Max(m => m[axis]);
            return raw.Select(m => max == min ? 0 : (2 * (m[axis] - min) / (max - min) - 1) * (axis == 0 ? -1 : 1)).ToArray();
        }).ToArray();
        var indices = deck.Select((m, i) => (m.Id, i)).ToDictionary(x => x.Id, x => x.i);
        var val = people.ToDictionary(p => p.Id, p => axes.Select((a, k) =>
        {
            var liked = decisions.Where(d => d.PlayerId == p.Id && d.Positive && indices.ContainsKey(d.MovieId)).ToArray();
            var sum = liked.Sum(d => d.Kind == "Super" ? 2 : 1);
            return (a, value: sum == 0 ? 0 : liked.Sum(d => normalized[k][indices[d.MovieId]] * (d.Kind == "Super" ? 2 : 1)) / sum);
        }).ToDictionary(x => x.a, x => x.value));
        return new { axes, val };
    }
}
