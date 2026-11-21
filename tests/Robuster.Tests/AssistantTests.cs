using Robuster.Core.Assistant;
using Xunit;

namespace Robuster.Tests;

public sealed class AssistantTests
{
    private readonly AssistantEngine _engine = new();

    [Theory]
    [InlineData("Как включить чит?", "mods")]
    [InlineData("Как войти в аккаунт?", "account")]
    [InlineData("Как подключиться к серверу?", "server_connect")]
    [InlineData("Почему не запускается игра?", "launch_error")]
    [InlineData("Как поменять тему?", "settings_theme")]
    [InlineData("Как включить ресурс-пак?", "packs")]
    [InlineData("Что умеешь?", "capabilities")]
    [InlineData("Почему не видит сервер?", "server_connect")]
    [InlineData("Ошибка при скачивании", "download_error")]
    [InlineData("Что такое хук?", "hooks_what")]
    [InlineData("Как включить прокси?", "proxy")]
    [InlineData("Как добавить картинки в вкладке тема?", "particles")]
    [InlineData("Как добавить картинки на фон?", "particles")]
    [InlineData("Как обрезать картинку вручную?", "particles")]
    [InlineData("Как убрать одну картинку?", "particles")]
    [InlineData("Что такое фоновые частицы?", "particles")]
    public void KnownQuestions_AreAnsweredByExpectedTopic(string question, string topicId)
    {
        var response = _engine.Answer(question);

        Assert.False(response.IsOffTopic);
        Assert.Equal(topicId, response.TopicId);
        Assert.NotEmpty(response.Text);
    }

    [Theory]
    [InlineData("Сколько лет Егорику?")]
    [InlineData("Как дела?")]
    [InlineData("Какая сегодня погода?")]
    [InlineData("Расскажи анекдот")]
    [InlineData("Кто такая твоя мама?")]
    [InlineData("Что такое SS14?")]
    [InlineData("Какие роли есть в SS14?")]
    [InlineData("Как играть в SS14?")]
    public void OffTopicQuestions_AreRefused(string question)
    {
        var response = _engine.Answer(question);

        Assert.True(response.IsOffTopic);
        Assert.Contains("только", response.Text, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void CheatAnswer_ExplainsWhereToEnablePatches()
    {
        var response = _engine.Answer("Как включить чит?");

        Assert.Contains("Модификации", response.Text);
        Assert.Contains("патч", response.Text, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void AccountAnswer_MentionsTwoFactorAndLocalProfile()
    {
        var response = _engine.Answer("Как войти в аккаунт?");

        Assert.Contains("2FA", response.Text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Локальный профиль", response.Text);
    }

    [Fact]
    public void EmptyInput_ReturnsPrompt()
    {
        var response = _engine.Answer("   ");

        Assert.False(response.IsOffTopic);
        Assert.Contains("Напиши вопрос", response.Text);
    }

    [Fact]
    public void ParticlesAnswer_ExplainsAddCropAndRemove()
    {
        var response = _engine.Answer("Как добавить картинки на фон?");

        Assert.Contains("Фоновые частицы", response.Text);
        Assert.Contains("Вырезать вручную", response.Text);
        Assert.Contains("крестик", response.Text);
    }
}