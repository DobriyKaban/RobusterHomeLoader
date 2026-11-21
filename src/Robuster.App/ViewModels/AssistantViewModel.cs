using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Robuster.App.Models;
using Robuster.Core.Assistant;
using Robuster.Core.Storage;

namespace Robuster.App.ViewModels;

public partial class AssistantViewModel : ViewModelBase
{
    private const string WelcomeText =
        "Привет! Я Роби — ИИ-помощник Robuster Home. Спроси про аккаунт, серверы, патчи и читы, ресурс-паки, картинки на фон или ошибки запуска. " +
        "Отвечаю только на темы лаунчера.";

    private readonly AssistantEngine _engine = new();
    private readonly ConfigRepository _config;
    private bool _suppressSettingSave;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowFab), nameof(ShowPanel))]
    private bool _isOpen;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowFab), nameof(ShowPanel))]
    private bool _isEnabled = true;

    [ObservableProperty] private string _inputText = string.Empty;
    [ObservableProperty] private bool _isTyping;

    public bool ShowFab => IsEnabled && !IsOpen;
    public bool ShowPanel => IsEnabled && IsOpen;

    public ObservableCollection<AssistantMessage> Messages { get; } = [];

    public IReadOnlyList<string> Suggestions { get; } =
    [
        "Как войти в аккаунт?",
        "Как включить чит?",
        "Как подключиться к серверу?",
        "Как добавить картинки на фон?",
        "Почему не запускается игра?"
    ];

    public AssistantViewModel(ConfigRepository? config = null)
    {
        _config = config ?? new ConfigRepository(new DatabaseService());
        Messages.Add(new AssistantMessage { Text = WelcomeText });

        _suppressSettingSave = true;
        try
        {
            IsEnabled = _config.GetValueAsync("assistant.enabled", true).GetAwaiter().GetResult();
        }
        catch
        {
            IsEnabled = true;
        }
        finally
        {
            _suppressSettingSave = false;
        }
    }

    partial void OnIsEnabledChanged(bool value)
    {
        if (!value) IsOpen = false;
        if (_suppressSettingSave) return;

        _ = _config.SetValueAsync("assistant.enabled", value);
    }

    [RelayCommand]
    private void Toggle()
    {
        if (!IsEnabled) return;
        IsOpen = !IsOpen;
    }

    [RelayCommand]
    private void Close() => IsOpen = false;

    [RelayCommand]
    private async Task AskAsync()
    {
        if (!IsEnabled || IsTyping) return;

        var question = InputText?.Trim() ?? string.Empty;
        if (question.Length == 0) return;

        InputText = string.Empty;
        AddMessage(question, isUser: true);
        IsTyping = true;
        try
        {
            await Task.Delay(420);
            var response = _engine.Answer(question);
            AddMessage(response.Text, isUser: false);
        }
        finally
        {
            IsTyping = false;
        }
    }

    [RelayCommand]
    private async Task AskSuggestionAsync(string? text)
    {
        if (!IsEnabled || IsTyping || string.IsNullOrWhiteSpace(text)) return;

        InputText = text;
        await AskAsync();
    }

    private void AddMessage(string text, bool isUser)
    {
        Messages.Add(new AssistantMessage { Text = text, IsUser = isUser });
        while (Messages.Count > 100)
            Messages.RemoveAt(0);
    }
}