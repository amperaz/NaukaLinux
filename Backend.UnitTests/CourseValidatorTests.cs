using Backend.DTOs;
using Backend.Models;
using Backend.Validation;

namespace Backend.UnitTests;

/// <summary>Walidacja kursu przed publikacją (CourseValidator).</summary>
public class CourseValidatorTests
{
    private static CreateQuizOptionDto Option(string text, bool isCorrect) => new() { OptionText = text, IsCorrect = isCorrect };

    private static CreateLessonBlockDto QuestionBlock(QuestionType type, string? text, params CreateQuizOptionDto[] options) => new()
    {
        Type = CourseValidator.LessonBlockTypeQuestion,
        QuestionText = text,
        QuestionType = type,
        Options = options.ToList()
    };

    private static List<CreateModuleDto> Course(params CreateLessonBlockDto[] blocks) =>
    [
        new CreateModuleDto
        {
            Title = "Podstawy",
            OrderIndex = 1,
            Lessons = [new CreateLessonDto { Title = "Nawigacja po katalogach", OrderIndex = 1, Blocks = blocks.ToList() }]
        }
    ];

    [Fact]
    public void ValidCourse_ReturnsNull()
    {
        var modules = Course(
            new CreateLessonBlockDto { Type = 0, TextContent = "Polecenie ls wyświetla zawartość katalogu." },
            QuestionBlock(QuestionType.MultipleChoice, "Co wyświetla zawartość katalogu?", Option("ls", true), Option("cd", false)),
            QuestionBlock(QuestionType.TrueFalse, "cd zmienia katalog", Option("Prawda", true), Option("Fałsz", false)),
            QuestionBlock(QuestionType.TextAnswer, "Jak sprawdzić bieżący katalog?", Option("pwd", true)));

        Assert.Null(CourseValidator.ValidateForPublish(modules));
    }

    [Fact]
    public void CourseWithoutLessons_IsRejected()
    {
        var modules = new List<CreateModuleDto> { new() { Title = "Pusty moduł" } };

        Assert.Equal("Dodaj co najmniej jedną lekcję, zanim opublikujesz kurs.", CourseValidator.ValidateForPublish(modules));
    }

    [Fact]
    public void CourseWithoutModules_IsRejected()
    {
        Assert.NotNull(CourseValidator.ValidateForPublish(new List<CreateModuleDto>()));
    }

    [Fact]
    public void ModuleWithoutTitle_IsRejected()
    {
        var modules = Course(new CreateLessonBlockDto { Type = 0, TextContent = "tekst" });
        modules[0].Title = "   ";

        Assert.Equal("Moduł 1 nie ma tytułu.", CourseValidator.ValidateForPublish(modules));
    }

    [Fact]
    public void LessonWithoutTitle_IsRejected()
    {
        var modules = Course(new CreateLessonBlockDto { Type = 0, TextContent = "tekst" });
        modules[0].Lessons[0].Title = "";

        Assert.Contains("lekcja bez tytułu", CourseValidator.ValidateForPublish(modules));
    }

    [Fact]
    public void QuestionWithoutText_IsRejected()
    {
        var modules = Course(QuestionBlock(QuestionType.MultipleChoice, null, Option("ls", true), Option("cd", false)));

        Assert.Contains("wpisz treść pytania", CourseValidator.ValidateForPublish(modules));
    }

    [Fact]
    public void MultipleChoiceWithOneOption_IsRejected()
    {
        var modules = Course(QuestionBlock(QuestionType.MultipleChoice, "Pytanie?", Option("ls", true)));

        Assert.Contains("co najmniej dwie odpowiedzi", CourseValidator.ValidateForPublish(modules));
    }

    [Fact]
    public void MultipleChoiceWithoutCorrectOption_IsRejected()
    {
        var modules = Course(QuestionBlock(QuestionType.MultipleChoice, "Pytanie?", Option("ls", false), Option("cd", false)));

        Assert.Contains("co najmniej jedną poprawną", CourseValidator.ValidateForPublish(modules));
    }

    [Fact]
    public void TrueFalseWithThreeOptions_IsRejected()
    {
        var modules = Course(QuestionBlock(QuestionType.TrueFalse, "Pytanie?",
            Option("Prawda", true), Option("Fałsz", false), Option("Nie wiem", false)));

        Assert.Contains("dokładnie dwie odpowiedzi", CourseValidator.ValidateForPublish(modules));
    }

    [Fact]
    public void TrueFalseWithTwoCorrectOptions_IsRejected()
    {
        var modules = Course(QuestionBlock(QuestionType.TrueFalse, "Pytanie?", Option("Prawda", true), Option("Fałsz", true)));

        Assert.Contains("dokładnie jedną poprawną", CourseValidator.ValidateForPublish(modules));
    }

    [Fact]
    public void TextAnswerWithoutAcceptedAnswers_IsRejected()
    {
        var modules = Course(QuestionBlock(QuestionType.TextAnswer, "Jak sprawdzić bieżący katalog?"));

        Assert.Contains("co najmniej jedną akceptowaną odpowiedź", CourseValidator.ValidateForPublish(modules));
    }

    [Fact]
    public void ErrorMessage_PointsToLessonAndQuestionNumber()
    {
        var modules = Course(
            QuestionBlock(QuestionType.TextAnswer, "Pierwsze pytanie", Option("pwd", true)),
            QuestionBlock(QuestionType.TextAnswer, "Drugie pytanie"));

        var error = CourseValidator.ValidateForPublish(modules);

        Assert.StartsWith("Lekcja „Nawigacja po katalogach”, pytanie 2:", error);
    }

    [Fact]
    public void IsQuestion_RecognisesQuestionByTypeOrText()
    {
        Assert.True(CourseValidator.IsQuestion(new CreateLessonBlockDto { Type = CourseValidator.LessonBlockTypeQuestion }));
        Assert.True(CourseValidator.IsQuestion(new CreateLessonBlockDto { Type = 0, QuestionText = "?" }));
        Assert.False(CourseValidator.IsQuestion(new CreateLessonBlockDto { Type = 0, TextContent = "tekst" }));
    }
}
