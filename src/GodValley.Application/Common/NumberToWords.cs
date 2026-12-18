namespace GodValley.Application.Common;

/// <summary>Converts invoice amounts to words, for example 1968 to "One Thousand Nine Hundred Sixty-Eight Rupees Only".</summary>
public static class NumberToWords
{
    private static readonly string[] Ones =
    [
        "Zero", "One", "Two", "Three", "Four", "Five", "Six", "Seven", "Eight", "Nine", "Ten", "Eleven", "Twelve",
        "Thirteen", "Fourteen", "Fifteen", "Sixteen", "Seventeen", "Eighteen", "Nineteen",
    ];

    private static readonly string[] Tens = ["", "", "Twenty", "Thirty", "Forty", "Fifty", "Sixty", "Seventy", "Eighty", "Ninety"];

    public static string Rupees(decimal amount)
    {
        amount = Math.Round(Math.Abs(amount), 2);
        var rupees = (long)Math.Floor(amount);
        var paisa = (int)((amount - rupees) * 100);
        var words = $"{Convert(rupees)} Rupees";
        if (paisa > 0) words += $" and {Convert(paisa)} Paisa";
        return words + " Only";
    }

    /// <summary>Uses the South Asian system (thousand, lakh, crore) familiar to Nepali guests.</summary>
    public static string Convert(long number)
    {
        if (number < 20) return Ones[number];
        if (number < 100) return Tens[number / 10] + (number % 10 > 0 ? "-" + Ones[number % 10] : "");
        if (number < 1000) return Ones[number / 100] + " Hundred" + (number % 100 > 0 ? " " + Convert(number % 100) : "");
        if (number < 100_000) return Convert(number / 1000) + " Thousand" + (number % 1000 > 0 ? " " + Convert(number % 1000) : "");
        if (number < 10_000_000) return Convert(number / 100_000) + " Lakh" + (number % 100_000 > 0 ? " " + Convert(number % 100_000) : "");
        return Convert(number / 10_000_000) + " Crore" + (number % 10_000_000 > 0 ? " " + Convert(number % 10_000_000) : "");
    }
}
