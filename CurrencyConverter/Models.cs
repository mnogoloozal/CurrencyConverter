using System.Text.Json.Serialization;

namespace CurrencyConverter;

// Модель одной валюты из ответа сайта ЦБ РФ.
public class CurrencyModel
{
    [JsonPropertyName("CharCode")]
    public string CharCode { get; set; } = "";

    [JsonPropertyName("Name")]
    public string Name { get; set; } = "";

    [JsonPropertyName("Value")]
    public decimal Value { get; set; }

    [JsonPropertyName("Nominal")]
    public int Nominal { get; set; }

    // Курс за одну единицу валюты в рублях.
    public decimal RatePerUnit => Nominal > 0 ? Value / Nominal : 0m;

    public string DisplayName => $"{Name} ({CharCode})";
}

// Полный ответ API.
public class CbrResponse
{
    [JsonPropertyName("Date")]
    public DateTime Date { get; set; }

    [JsonPropertyName("Valute")]
    public Dictionary<string, CurrencyModel>? Valute { get; set; }
}
