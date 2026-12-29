namespace GodValley.Web.Services;

/// <summary>Carries a success message to the page opened next, so a form can go back to its list and still say what was saved.</summary>
public sealed class PageNotice
{
    private string? next;

    public void ForNextPage(string message) => next = message;

    /// <summary>The message for the page just opened. It is given once.</summary>
    public string? Take()
    {
        var message = next;
        next = null;
        return message;
    }
}
