namespace KinoMatch.Web.Services;

public static class Ru
{
    /// <summary>1 фильм, 2 фильма, 5 фильмов.</summary>
    public static string Plural(int n, string one, string few, string many)
    {
        var d = Math.Abs(n) % 100;
        if (d is >= 11 and <= 14) return many;
        return (d % 10) switch { 1 => one, >= 2 and <= 4 => few, _ => many };
    }
}
