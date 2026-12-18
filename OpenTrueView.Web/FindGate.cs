namespace OpenTrueView.Web;

/// <summary>One "Find cameras" search at a time - see the endpoint for why.</summary>
public static class FindGate
{
    public static readonly SemaphoreSlim Gate = new(1, 1);
}
