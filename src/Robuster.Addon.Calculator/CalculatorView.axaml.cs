using Avalonia.Controls;
using Avalonia.Interactivity;

namespace Robuster.Addon.Calculator;

public partial class CalculatorView : UserControl
{
    private string _display = "0";
    private string _pending = "";
    private string? _operation;
    private bool _freshEntry = true;

    public CalculatorView()
    {
        InitializeComponent();
    }

    private void OnKey(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Content: string key }) return;
        Handle(key);
    }

    private void Handle(string key)
    {
        if (key.Length == 1 && char.IsDigit(key[0])) AppendDigit(key);
        else if (key == ",") AppendComma();
        else if (key is "C" or "±" or "%") HandleUtility(key);
        else if (key is "+" or "−" or "×" or "÷") SetOperation(key);
        else if (key == "=") Evaluate();
        UpdateDisplay();
    }

    private void AppendDigit(string digit)
    {
        if (_freshEntry)
        {
            _display = digit;
            _freshEntry = false;
        }
        else if (_display.Length < 16)
        {
            _display = _display == "0" ? digit : _display + digit;
        }
    }

    private void AppendComma()
    {
        if (_freshEntry)
        {
            _display = "0,";
            _freshEntry = false;
        }
        else if (!_display.Contains(','))
        {
            _display += ",";
        }
    }

    private void HandleUtility(string key)
    {
        switch (key)
        {
            case "C":
                _display = "0";
                _pending = "";
                _operation = null;
                _freshEntry = true;
                break;
            case "±":
                _display = _display.StartsWith('-') ? _display[1..] : "-" + _display;
                break;
            case "%":
                if (TryGetNumber(_display, out var value))
                    _display = Format(value / 100);
                break;
        }
    }

    private void SetOperation(string op)
    {
        if (_operation != null && !_freshEntry) Evaluate();
        else if (_operation != null) _pending = _display;
        else _pending = _display;

        _operation = op;
        _freshEntry = true;
    }

    private void Evaluate()
    {
        if (_operation == null || _pending.Length == 0) return;
        if (!TryGetNumber(_pending, out var left) || !TryGetNumber(_display, out var right)) return;

        var result = _operation switch
        {
            "+" => left + right,
            "−" => left - right,
            "×" => left * right,
            "÷" => Math.Abs(right) < double.Epsilon ? double.NaN : left / right,
            _ => right
        };

        _display = Format(result);
        _pending = "";
        _operation = null;
        _freshEntry = true;
    }

    private void UpdateDisplay()
    {
        if (Display == null) return;
        Display.Text = _display;
        History.Text = _pending.Length > 0 ? $"{_pending} {(_operation ?? "")}" : "";
    }

    private static bool TryGetNumber(string text, out double value) =>
        double.TryParse(text.Replace(',', '.'), System.Globalization.CultureInfo.InvariantCulture, out value);

    private static string Format(double value)
    {
        if (double.IsNaN(value) || double.IsInfinity(value)) return "Ошибка";
        var rounded = Math.Round(value, 10);
        return rounded.ToString("0.##########").Replace('.', ',');
    }
}
