using Backend.Models;
using Backend.Service;

namespace Backend.UnitTests;

/// <summary>Logika oceniania odpowiedzi kursanta (AnswerEvaluator).</summary>
public class AnswerEvaluatorTests
{
    private static LessonBlock Question(QuestionType type, params (int Id, string Text, bool IsCorrect)[] options) => new()
    {
        Id = 1,
        Type = 1,
        QuestionText = "Pytanie testowe",
        QuestionType = type,
        Options = options
            .Select(option => new QuizOption { Id = option.Id, OptionText = option.Text, IsCorrect = option.IsCorrect })
            .ToList()
    };

    // --- wielokrotny wybór ---

    [Fact]
    public void MultipleChoice_AllCorrectOptionsSelected_IsCorrect()
    {
        var block = Question(QuestionType.MultipleChoice, (1, "ls", true), (2, "dir", true), (3, "cd", false));

        Assert.True(AnswerEvaluator.Evaluate(block, [1, 2], null));
    }

    [Fact]
    public void MultipleChoice_OnlySomeCorrectOptionsSelected_IsWrong()
    {
        var block = Question(QuestionType.MultipleChoice, (1, "ls", true), (2, "dir", true), (3, "cd", false));

        Assert.False(AnswerEvaluator.Evaluate(block, [1], null));
    }

    [Fact]
    public void MultipleChoice_CorrectPlusWrongOptionSelected_IsWrong()
    {
        var block = Question(QuestionType.MultipleChoice, (1, "ls", true), (2, "cd", false));

        Assert.False(AnswerEvaluator.Evaluate(block, [1, 2], null));
    }

    [Fact]
    public void MultipleChoice_NoSelection_IsWrong()
    {
        var block = Question(QuestionType.MultipleChoice, (1, "ls", true), (2, "cd", false));

        Assert.False(AnswerEvaluator.Evaluate(block, null, null));
        Assert.False(AnswerEvaluator.Evaluate(block, [], null));
    }

    [Fact]
    public void MultipleChoice_QuestionWithoutCorrectOption_IsAlwaysWrong()
    {
        var block = Question(QuestionType.MultipleChoice, (1, "ls", false), (2, "cd", false));

        Assert.False(AnswerEvaluator.Evaluate(block, [], null));
        Assert.False(AnswerEvaluator.Evaluate(block, [1], null));
    }

    [Fact]
    public void MultipleChoice_DuplicatedIdsInAnswer_AreTreatedAsOneSelection()
    {
        var block = Question(QuestionType.MultipleChoice, (1, "ls", true), (2, "cd", false));

        Assert.True(AnswerEvaluator.Evaluate(block, [1, 1], null));
    }

    // --- prawda / fałsz ---

    [Fact]
    public void TrueFalse_CorrectOptionSelected_IsCorrect()
    {
        var block = Question(QuestionType.TrueFalse, (10, "Prawda", true), (11, "Fałsz", false));

        Assert.True(AnswerEvaluator.Evaluate(block, [10], null));
    }

    [Fact]
    public void TrueFalse_WrongOptionSelected_IsWrong()
    {
        var block = Question(QuestionType.TrueFalse, (10, "Prawda", true), (11, "Fałsz", false));

        Assert.False(AnswerEvaluator.Evaluate(block, [11], null));
    }

    [Fact]
    public void TrueFalse_BothOptionsSelected_IsWrong()
    {
        var block = Question(QuestionType.TrueFalse, (10, "Prawda", true), (11, "Fałsz", false));

        Assert.False(AnswerEvaluator.Evaluate(block, [10, 11], null));
    }

    [Fact]
    public void TrueFalse_OptionFromAnotherQuestion_IsWrong()
    {
        var block = Question(QuestionType.TrueFalse, (10, "Prawda", true), (11, "Fałsz", false));

        Assert.False(AnswerEvaluator.Evaluate(block, [999], null));
    }

    // --- odpowiedź tekstowa ---

    [Theory]
    [InlineData("pwd")]
    [InlineData("  pwd  ")]
    [InlineData("\tpwd\n")]
    public void TextAnswer_MatchesIgnoringSurroundingWhitespace(string answer)
    {
        var block = Question(QuestionType.TextAnswer, (1, "pwd", true));

        Assert.True(AnswerEvaluator.Evaluate(block, null, answer));
    }

    [Theory]
    [InlineData("rm -rf katalog")]
    [InlineData("rm   -rf    katalog")]  // wielokrotne spacje w środku są zwijane do jednej
    [InlineData(" rm -rf\tkatalog ")]
    public void TextAnswer_ExtraSpacesInsideCommand_AreIgnored(string answer)
    {
        var block = Question(QuestionType.TextAnswer, (1, "rm -rf katalog", true));

        Assert.True(AnswerEvaluator.Evaluate(block, null, answer));
    }

    [Theory]
    [InlineData("PWD")]
    [InlineData("Pwd")]
    public void TextAnswer_IsCaseSensitive(string answer)
    {
        // W Linuksie wielkość liter ma znaczenie: "pwd" działa, "PWD" - nie.
        var block = Question(QuestionType.TextAnswer, (1, "pwd", true));

        Assert.False(AnswerEvaluator.Evaluate(block, null, answer));
    }

    [Fact]
    public void TextAnswer_OptionsDifferingOnlyByCase_AreDifferentAnswers()
    {
        // uname -s (nazwa jądra) i uname -S to różne polecenia
        var block = Question(QuestionType.TextAnswer, (1, "uname -s", true));

        Assert.True(AnswerEvaluator.Evaluate(block, null, "uname -s"));
        Assert.False(AnswerEvaluator.Evaluate(block, null, "uname -S"));
    }

    [Fact]
    public void TextAnswer_AnyOfSeveralAcceptedAnswers_IsCorrect()
    {
        var block = Question(QuestionType.TextAnswer, (1, "rm -r katalog", true), (2, "rm -rf katalog", true));

        Assert.True(AnswerEvaluator.Evaluate(block, null, "rm -r katalog"));
        Assert.True(AnswerEvaluator.Evaluate(block, null, "rm -rf katalog"));
    }

    [Theory]
    [InlineData("ls")]
    [InlineData("pw d")]
    [InlineData("pwdd")]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public void TextAnswer_WrongOrEmpty_IsWrong(string? answer)
    {
        var block = Question(QuestionType.TextAnswer, (1, "pwd", true));

        Assert.False(AnswerEvaluator.Evaluate(block, null, answer));
    }

    [Fact]
    public void TextAnswer_EmptyAnswer_DoesNotMatchEmptyAcceptedAnswer()
    {
        var block = Question(QuestionType.TextAnswer, (1, "   ", true));

        Assert.False(AnswerEvaluator.Evaluate(block, null, ""));
    }

    // --- normalizacja tekstu (używana też w statystykach mentora) ---

    [Theory]
    [InlineData("  ls   -la  ", "ls -la")]
    [InlineData("ls\t-la\n", "ls -la")]
    [InlineData("LS -LA", "LS -LA")]   // wielkość liter zostaje
    [InlineData("", "")]
    [InlineData(null, "")]
    public void NormalizeTextAnswer_CollapsesWhitespaceButKeepsCase(string? input, string expected)
    {
        Assert.Equal(expected, AnswerEvaluator.NormalizeTextAnswer(input));
    }

    [Theory]
    [InlineData("ls -la", "ls  -la", true)]
    [InlineData("ls -la", "ls -LA", false)]
    [InlineData("ls -la", "", false)]
    [InlineData(null, null, false)]
    public void TextMatches_ComparesNormalizedTextCaseSensitively(string? accepted, string? answer, bool expected)
    {
        Assert.Equal(expected, AnswerEvaluator.TextMatches(accepted, answer));
    }

    [Fact]
    public void TextAnswer_MatchingAnOptionMarkedAsIncorrect_IsWrong()
    {
        var block = Question(QuestionType.TextAnswer, (1, "pwd", true), (2, "cwd", false));

        Assert.False(AnswerEvaluator.Evaluate(block, null, "cwd"));
    }

    // --- pozostałe ---

    [Fact]
    public void Flashcard_IsNeverGradedAsCorrect()
    {
        var block = Question(QuestionType.Flashcard, (1, "cokolwiek", true));

        Assert.False(AnswerEvaluator.Evaluate(block, [1], "cokolwiek"));
    }

    [Fact]
    public void IsQuestion_DependsOnQuestionText()
    {
        Assert.True(AnswerEvaluator.IsQuestion(new LessonBlock { QuestionText = "Co robi ls?" }));
        Assert.False(AnswerEvaluator.IsQuestion(new LessonBlock { TextContent = "Zwykły tekst lekcji" }));
    }

    [Fact]
    public void PointsPerCorrectAnswer_IsTen()
    {
        Assert.Equal(10, AnswerEvaluator.PointsPerCorrectAnswer);
    }
}
