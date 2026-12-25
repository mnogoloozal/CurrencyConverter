using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using Microsoft.Maui.Storage;

namespace CurrencyConverter;

public class MainViewModel : INotifyPropertyChanged
{
    private readonly CbrService _cbrService = new();

    private CancellationTokenSource? _loadCancellation;
    private bool _isUpdating;
    private bool _isBusy;
    private bool _initialized;
    private int _loadNumber;

    private DateTime _selectedDate = DateTime.Today;
    private CurrencyModel? _currencyFrom;
    private CurrencyModel? _currencyTo;
    private string _amountFrom = "1";
    private string _amountTo = "";
    private string _rateDateLabel = "Курс ещё не загружен";
    private string _loadingMessage = "";
    private string _errorMessage = "";

    public ObservableCollection<CurrencyModel> Currencies { get; } = new();

    public DateTime MaximumDate => DateTime.Today;

    public string SelectedDateText =>
        $"Выбрана дата: {_selectedDate:dd.MM.yyyy}";

    public Command LoadDataCommand { get; }
    public Command SwapCommand { get; }

    public MainViewModel()
    {
        if (DateTime.TryParse(
            Preferences.Default.Get("selected_date", ""),
            CultureInfo.InvariantCulture,
            DateTimeStyles.RoundtripKind,
            out DateTime savedDate))
        {
            _selectedDate = savedDate.Date;

            if (_selectedDate > DateTime.Today)
                _selectedDate = DateTime.Today;
        }

        _amountFrom = Preferences.Default.Get("amount_from", "1");
        _amountTo = Preferences.Default.Get("amount_to", "");

        LoadDataCommand = new Command(async () => await LoadDataAsync());
        SwapCommand = new Command(SwapCurrencies);
    }

    public Task InitializeAsync()
    {
        if (_initialized)
            return Task.CompletedTask;

        _initialized = true;
        return LoadDataAsync();
    }

    public DateTime SelectedDate
    {
        get => _selectedDate;
        set
        {
            DateTime newDate = value.Date > DateTime.Today
                ? DateTime.Today
                : value.Date;

            if (_selectedDate == newDate)
                return;

            _selectedDate = newDate;
            OnPropertyChanged();
            OnPropertyChanged(nameof(SelectedDateText));

            Preferences.Default.Set("selected_date", newDate.ToString("O"));
            LoadDataCommand.Execute(null);
        }
    }

    public CurrencyModel? CurrencyFrom
    {
        get => _currencyFrom;
        set
        {
            if (ReferenceEquals(_currencyFrom, value))
                return;

            _currencyFrom = value;
            OnPropertyChanged();

            if (!_isUpdating && value != null)
            {
                Preferences.Default.Set("currency_from", value.CharCode);
                Recalculate();
            }
        }
    }

    public CurrencyModel? CurrencyTo
    {
        get => _currencyTo;
        set
        {
            if (ReferenceEquals(_currencyTo, value))
                return;

            _currencyTo = value;
            OnPropertyChanged();

            if (!_isUpdating && value != null)
            {
                Preferences.Default.Set("currency_to", value.CharCode);
                Recalculate();
            }
        }
    }

    public string AmountFrom
    {
        get => _amountFrom;
        set
        {
            if (_amountFrom == value)
                return;

            _amountFrom = value;
            OnPropertyChanged();
            Preferences.Default.Set("amount_from", value);

            if (!_isUpdating)
            {
                Preferences.Default.Set("last_edited", "from");
                RecalculateFrom();
            }
        }
    }

    public string AmountTo
    {
        get => _amountTo;
        set
        {
            if (_amountTo == value)
                return;

            _amountTo = value;
            OnPropertyChanged();
            Preferences.Default.Set("amount_to", value);

            if (!_isUpdating)
            {
                Preferences.Default.Set("last_edited", "to");
                RecalculateTo();
            }
        }
    }

    public string RateDateLabel
    {
        get => _rateDateLabel;
        set
        {
            if (_rateDateLabel == value)
                return;

            _rateDateLabel = value;
            OnPropertyChanged();
        }
    }

    public string LoadingMessage
    {
        get => _loadingMessage;
        set
        {
            if (_loadingMessage == value)
                return;

            _loadingMessage = value;
            OnPropertyChanged();
        }
    }

    public string ErrorMessage
    {
        get => _errorMessage;
        set
        {
            if (_errorMessage == value)
                return;

            _errorMessage = value;
            OnPropertyChanged();
        }
    }

    public bool IsBusy
    {
        get => _isBusy;
        set
        {
            if (_isBusy == value)
                return;

            _isBusy = value;
            OnPropertyChanged();
        }
    }

    private async Task LoadDataAsync()
    {
        _loadCancellation?.Cancel();
        _loadCancellation?.Dispose();
        _loadCancellation = new CancellationTokenSource();

        CancellationToken token = _loadCancellation.Token;
        int currentLoad = Interlocked.Increment(ref _loadNumber);
        DateTime requestedDate = SelectedDate.Date;

        IsBusy = true;
        ErrorMessage = "";
        LoadingMessage = $"Поиск курса за {requestedDate:dd.MM.yyyy}...";
        RateDateLabel = $"Выбрана дата: {requestedDate:dd.MM.yyyy}";

        string savedFrom = CurrencyFrom?.CharCode
            ?? Preferences.Default.Get("currency_from", "USD");
        string savedTo = CurrencyTo?.CharCode
            ?? Preferences.Default.Get("currency_to", "EUR");

        try
        {
            CbrResponse? data = await _cbrService.GetRatesForDateAsync(
                requestedDate,
                token,
                checkingDate =>
                {
                    if (currentLoad == _loadNumber && !token.IsCancellationRequested)
                    {
                        LoadingMessage =
                            $"Проверяем наличие курса за {checkingDate:dd.MM.yyyy}...";
                    }
                });

            if (token.IsCancellationRequested || currentLoad != _loadNumber)
                return;

            if (data?.Valute == null)
            {
                RateDateLabel = $"Курс для {requestedDate:dd.MM.yyyy} не найден";
                LoadingMessage = "Поиск завершён";
                ErrorMessage =
                    "Не удалось найти опубликованный курс за предыдущие 30 дней.";
                return;
            }

            _isUpdating = true;

            // Убираем старые объекты, чтобы Picker и расчёт получили
            // новые экземпляры валют с курсами выбранной даты.
            CurrencyFrom = null;
            CurrencyTo = null;
            Currencies.Clear();

            Currencies.Add(new CurrencyModel
            {
                CharCode = "RUB",
                Name = "Российский рубль",
                Value = 1m,
                Nominal = 1
            });

            foreach (CurrencyModel currency in data.Valute.Values)
                Currencies.Add(currency);

            CurrencyFrom = Currencies.FirstOrDefault(
                c => c.CharCode == savedFrom)
                ?? Currencies.FirstOrDefault(c => c.CharCode == "USD")
                ?? Currencies[0];

            CurrencyTo = Currencies.FirstOrDefault(
                c => c.CharCode == savedTo)
                ?? Currencies.FirstOrDefault(c => c.CharCode == "EUR")
                ?? Currencies[0];

            _isUpdating = false;

            if (data.Date.Date == requestedDate.Date)
            {
                RateDateLabel = $"Курс на {data.Date:dd.MM.yyyy}";
            }
            else
            {
                RateDateLabel =
                    $"На {requestedDate:dd.MM.yyyy} курс не публиковался. " +
                    $"Использован курс от {data.Date:dd.MM.yyyy}.";
            }

            Preferences.Default.Set("currency_from", CurrencyFrom.CharCode);
            Preferences.Default.Set("currency_to", CurrencyTo.CharCode);

            if (Preferences.Default.Get("last_edited", "from") == "to")
                RecalculateTo();
            else
                RecalculateFrom();

            LoadingMessage = "Курсы успешно загружены";
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // Пользователь выбрал другую дату — предыдущий поиск отменён.
        }
        catch (Exception ex)
        {
            _isUpdating = false;

            if (currentLoad == _loadNumber)
            {
                RateDateLabel = "Не удалось загрузить курс";
                LoadingMessage = "Загрузка завершилась с ошибкой";
                ErrorMessage = ex.Message;
            }
        }
        finally
        {
            if (currentLoad == _loadNumber)
                IsBusy = false;
        }
    }

    private void SwapCurrencies()
    {
        if (CurrencyFrom == null || CurrencyTo == null)
            return;

        _isUpdating = true;

        CurrencyModel oldFrom = CurrencyFrom;
        CurrencyFrom = CurrencyTo;
        CurrencyTo = oldFrom;

        _isUpdating = false;

        Preferences.Default.Set("currency_from", CurrencyFrom.CharCode);
        Preferences.Default.Set("currency_to", CurrencyTo.CharCode);

        Recalculate();
    }

    private void Recalculate()
    {
        if (Preferences.Default.Get("last_edited", "from") == "to")
            RecalculateTo();
        else
            RecalculateFrom();
    }

    private static bool TryParseAmount(string? text, out decimal amount)
    {
        string normalized = (text ?? "").Trim().Replace(',', '.');

        return decimal.TryParse(
            normalized,
            NumberStyles.Number,
            CultureInfo.InvariantCulture,
            out amount);
    }

    private void RecalculateFrom()
    {
        if (CurrencyFrom == null || CurrencyTo == null ||
            CurrencyTo.RatePerUnit == 0 ||
            !TryParseAmount(AmountFrom, out decimal amount))
            return;

        decimal result =
            amount * CurrencyFrom.RatePerUnit / CurrencyTo.RatePerUnit;

        _isUpdating = true;
        try
        {
            AmountTo = result.ToString("0.########", CultureInfo.CurrentCulture);
        }
        finally
        {
            _isUpdating = false;
        }
    }

    private void RecalculateTo()
    {
        if (CurrencyFrom == null || CurrencyTo == null ||
            CurrencyFrom.RatePerUnit == 0 ||
            !TryParseAmount(AmountTo, out decimal amount))
            return;

        decimal result =
            amount * CurrencyTo.RatePerUnit / CurrencyFrom.RatePerUnit;

        _isUpdating = true;
        try
        {
            AmountFrom = result.ToString("0.########", CultureInfo.CurrentCulture);
        }
        finally
        {
            _isUpdating = false;
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(
            this,
            new PropertyChangedEventArgs(propertyName));
    }
}
