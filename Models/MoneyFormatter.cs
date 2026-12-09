using System.Globalization;

namespace MoneyManagerPro.Models;

public static class MoneyFormatter
{
    public static string CurrencyCode { get; private set; } = "PKR";

    public static string CurrencySymbol => CurrencyCode switch
    {
        "USD" => "$",
        "EUR" => "€",
        "GBP" => "£",
        "INR" => "₹",
        _ => "Rs."
    };

    public static void SetCurrency(string currencyCode)
    {
        if (currencyCode is not ("PKR" or "USD" or "EUR" or "GBP" or "INR"))
            throw new ArgumentOutOfRangeException(nameof(currencyCode), "Choose a supported currency.");
        CurrencyCode = currencyCode;
    }

    public static string Format(decimal amount) => $"{CurrencySymbol} {amount:N2}";
}
