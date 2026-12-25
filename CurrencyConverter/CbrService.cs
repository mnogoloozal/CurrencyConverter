using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;

namespace CurrencyConverter;

public class CbrService
{
    // Сервис сайта просит не отправлять чаще одного запроса в секунду.
    // Один общий интервал используется для всех экземпляров сервиса.
    private static readonly SemaphoreSlim RequestLock = new(1, 1);
    private static readonly TimeSpan RequestInterval =
        TimeSpan.FromMilliseconds(1100);

    private static DateTime _lastRequestUtc = DateTime.MinValue;

    // Кэш не позволяет повторно запрашивать уже загруженную дату.
    private static readonly Dictionary<DateOnly, CbrResponse> Cache = new();
    private static readonly object CacheLock = new();

    private readonly HttpClient _httpClient = new()
    {
        Timeout = TimeSpan.FromSeconds(15)
    };

    public CbrService()
    {
        _httpClient.DefaultRequestHeaders.UserAgent.Add(
            new ProductInfoHeaderValue("Mozilla", "5.0"));
    }

    public async Task<CbrResponse?> GetRatesForDateAsync(
        DateTime date,
        CancellationToken cancellationToken = default,
        Action<DateTime>? onCheckingDate = null)
    {
        DateTime requestedDate = date.Date;

        if (requestedDate > DateTime.Today)
            requestedDate = DateTime.Today;

        // Максимум 30 календарных дат, начиная с выбранной.
        for (int dayOffset = 0; dayOffset < 30; dayOffset++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            DateTime checkDate = requestedDate.AddDays(-dayOffset);
            DateOnly cacheKey = DateOnly.FromDateTime(checkDate);

            lock (CacheLock)
            {
                if (Cache.TryGetValue(cacheKey, out CbrResponse? cached))
                    return cached;
            }

            onCheckingDate?.Invoke(checkDate);

            await RequestLock.WaitAsync(cancellationToken);

            try
            {
                // Проверяем кэш ещё раз: пока ожидали очередь, другой запрос
                // мог уже загрузить ту же дату.
                lock (CacheLock)
                {
                    if (Cache.TryGetValue(cacheKey, out CbrResponse? cached))
                        return cached;
                }

                TimeSpan wait = RequestInterval -
                    (DateTime.UtcNow - _lastRequestUtc);

                if (wait > TimeSpan.Zero)
                    await Task.Delay(wait, cancellationToken);

                cancellationToken.ThrowIfCancellationRequested();

                _lastRequestUtc = DateTime.UtcNow;

                string url;

                if (checkDate == DateTime.Today)
                {
                    url = "https://www.cbr-xml-daily.ru/daily_json.js";
                }
                else
                {
                    // InvariantCulture гарантирует именно '/' в URL
                    // независимо от региональных настроек Windows.
                    string datePath = checkDate.ToString(
                        "yyyy/MM/dd",
                        CultureInfo.InvariantCulture);

                    url = $"https://www.cbr-xml-daily.ru/archive/{datePath}/daily_json.js";
                }

                using HttpResponseMessage response =
                    await _httpClient.GetAsync(url, cancellationToken);

                if (response.StatusCode == HttpStatusCode.NotFound ||
                    response.StatusCode == HttpStatusCode.Gone)
                {
                    // На этот день архив не опубликован. Ищем предыдущий день.
                    continue;
                }

                if ((int)response.StatusCode == 429)
                {
                    throw new InvalidOperationException(
                        "Сервис временно ограничил количество запросов. " +
                        "Подождите немного и повторите загрузку.");
                }

                response.EnsureSuccessStatusCode();

                string json =
                    await response.Content.ReadAsStringAsync(cancellationToken);

                CbrResponse? data =
                    JsonSerializer.Deserialize<CbrResponse>(json);

                if (data?.Valute == null || data.Valute.Count == 0)
                    continue;

                foreach (KeyValuePair<string, CurrencyModel> item in data.Valute)
                {
                    if (string.IsNullOrWhiteSpace(item.Value.CharCode))
                        item.Value.CharCode = item.Key;
                }

                lock (CacheLock)
                {
                    Cache[cacheKey] = data;
                    Cache[DateOnly.FromDateTime(data.Date.Date)] = data;
                }

                return data;
            }
            finally
            {
                RequestLock.Release();
            }
        }

        return null;
    }
}
