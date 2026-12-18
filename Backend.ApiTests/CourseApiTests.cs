using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Backend.ApiTests.Infrastructure;
using Backend.DTOs;
using Backend.Models;
using Microsoft.EntityFrameworkCore;

namespace Backend.ApiTests;

/// <summary>Pobieranie kursów, zapis na kurs, przesyłanie odpowiedzi, zapis postępów, kreator kursów.</summary>
public class CourseApiTests : IClassFixture<NaukaLinuxApiFactory>
{
    private readonly NaukaLinuxApiFactory _factory;

    public CourseApiTests(NaukaLinuxApiFactory factory)
    {
        _factory = factory;
    }

    /// <summary>Mentor z kursem i kursant (opcjonalnie zapisany na ten kurs).</summary>
    private async Task<(SeededCourse Course, HttpClient Student, User StudentUser)> ArrangeAsync(bool enrolled = true, bool published = true)
    {
        var mentor = await _factory.CreateUserAsync("Mentor");
        var course = await TestData.SeedCourseAsync(_factory, mentor.Id, published);
        var student = await _factory.CreateUserAsync("User");
        if (enrolled) await TestData.EnrollAsync(_factory, student.Id, course.CourseId);

        return (course, _factory.CreateClientFor(student), student);
    }

    private static Task<HttpResponseMessage> AnswerAsync(HttpClient client, int blockId, int[]? optionIds = null, string? textAnswer = null) =>
        client.PostAsJsonAsync($"/api/student/verify-block/{blockId}", new { optionIds, textAnswer });

    private static async Task<bool> IsCorrectAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return body.GetProperty("isCorrect").GetBoolean();
    }

    // ---------- lista kursów i zapis na kurs ----------

    [Fact]
    public async Task PublishedCourses_ContainPublishedCourse_ButNotDraft()
    {
        var mentor = await _factory.CreateUserAsync("Mentor");
        var published = await TestData.SeedCourseAsync(_factory, mentor.Id, published: true);
        var draft = await TestData.SeedCourseAsync(_factory, mentor.Id, published: false);

        var response = await _factory.CreateClient().GetAsync("/api/courses/published");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains(published.Title, body);
        Assert.DoesNotContain(draft.Title, body);
    }

    [Fact]
    public async Task CourseContent_RequiresEnrollment()
    {
        var (course, student, _) = await ArrangeAsync(enrolled: false);

        var beforeEnroll = await student.GetAsync($"/api/courses/{course.CourseId}/content");
        var enroll = await student.PostAsync($"/api/courses/{course.CourseId}/enroll", null);
        var afterEnroll = await student.GetAsync($"/api/courses/{course.CourseId}/content");

        Assert.Equal(HttpStatusCode.Forbidden, beforeEnroll.StatusCode);
        Assert.Equal(HttpStatusCode.OK, enroll.StatusCode);
        Assert.Equal(HttpStatusCode.OK, afterEnroll.StatusCode);
    }

    [Fact]
    public async Task Enroll_Twice_CreatesSingleEnrollment()
    {
        var (course, student, studentUser) = await ArrangeAsync(enrolled: false);

        await student.PostAsync($"/api/courses/{course.CourseId}/enroll", null);
        await student.PostAsync($"/api/courses/{course.CourseId}/enroll", null);

        var count = await _factory.WithDbAsync(db => db.CourseEnrollments
            .CountAsync(e => e.CourseId == course.CourseId && e.UserId == studentUser.Id));
        Assert.Equal(1, count);
    }

    [Fact]
    public async Task Enroll_InDraftCourse_Returns404()
    {
        var (course, student, _) = await ArrangeAsync(enrolled: false, published: false);

        var response = await student.PostAsync($"/api/courses/{course.CourseId}/enroll", null);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    private static List<QuizOptionContentDto> AllOptions(CourseContentDto content) =>
        content.Modules.SelectMany(module => module.Lessons)
            .SelectMany(lesson => lesson.Blocks)
            .SelectMany(block => block.Options)
            .ToList();

    [Fact]
    public async Task CourseContent_ForStudent_DoesNotRevealCorrectAnswers()
    {
        var (course, student, _) = await ArrangeAsync();

        var content = await student.GetFromJsonAsync<CourseContentDto>($"/api/courses/{course.CourseId}/content");

        Assert.NotNull(content);
        Assert.Equal(course.CourseId, content!.Id);
        Assert.Equal(2, content.Modules.Single().Lessons.Count);
        Assert.Contains(content.Modules[0].Lessons[0].Blocks,
            block => block.QuestionText == "Które polecenie wyświetla zawartość katalogu?");
        Assert.NotEmpty(AllOptions(content));
        Assert.All(AllOptions(content), option => Assert.Null(option.IsCorrect)); // klucz odpowiedzi ukryty
    }

    [Fact]
    public async Task CourseContent_ForAuthor_ContainsAnswerKey()
    {
        var mentor = await _factory.CreateUserAsync("Mentor");
        var course = await TestData.SeedCourseAsync(_factory, mentor.Id, published: false);

        var content = await _factory.CreateClientFor(mentor).GetFromJsonAsync<CourseContentDto>($"/api/courses/{course.CourseId}/content");

        Assert.All(AllOptions(content!), option => Assert.NotNull(option.IsCorrect));
        Assert.Contains(AllOptions(content!), option => option.Id == course.McCorrectOptionId && option.IsCorrect == true);
    }

    [Fact]
    public async Task GetCourse_NonExisting_Returns404()
    {
        var (_, student, _) = await ArrangeAsync();

        var response = await student.GetAsync("/api/student/course/999999");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    // ---------- odpowiedzi na pytania ----------

    [Fact]
    public async Task Answer_CorrectOption_IsCorrect_AndIsSaved()
    {
        var (course, student, studentUser) = await ArrangeAsync();

        var isCorrect = await IsCorrectAsync(await AnswerAsync(student, course.McQuestionId, [course.McCorrectOptionId]));

        Assert.True(isCorrect);
        var saved = await _factory.WithDbAsync(db => db.StudentAnswers
            .SingleAsync(a => a.UserId == studentUser.Id && a.LessonBlockId == course.McQuestionId));
        Assert.True(saved.IsCorrect);
    }

    [Fact]
    public async Task Answer_WrongOption_IsWrong()
    {
        var (course, student, _) = await ArrangeAsync();

        Assert.False(await IsCorrectAsync(await AnswerAsync(student, course.McQuestionId, [course.McWrongOptionId])));
    }

    [Fact]
    public async Task Answer_Text_IgnoresExtraSpaces()
    {
        var (course, student, _) = await ArrangeAsync();

        Assert.True(await IsCorrectAsync(await AnswerAsync(student, course.TextQuestionId, textAnswer: "  pwd ")));
    }

    [Fact]
    public async Task Answer_Text_IsCaseSensitive()
    {
        var (course, student, _) = await ArrangeAsync();

        Assert.False(await IsCorrectAsync(await AnswerAsync(student, course.TextQuestionId, textAnswer: "PWD")));
    }

    [Fact]
    public async Task Answer_ChangedAnswer_OverwritesPreviousOne()
    {
        var (course, student, studentUser) = await ArrangeAsync();

        await AnswerAsync(student, course.McQuestionId, [course.McWrongOptionId]);
        await AnswerAsync(student, course.McQuestionId, [course.McCorrectOptionId]);

        var answers = await _factory.WithDbAsync(db => db.StudentAnswers
            .Where(a => a.UserId == studentUser.Id && a.LessonBlockId == course.McQuestionId)
            .ToListAsync());
        Assert.Single(answers);
        Assert.True(answers[0].IsCorrect);
    }

    [Fact]
    public async Task Answer_OptionFromAnotherQuestion_Returns400()
    {
        var (course, student, _) = await ArrangeAsync();

        var response = await AnswerAsync(student, course.McQuestionId, [999999]);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Answer_Empty_Returns400()
    {
        var (course, student, _) = await ArrangeAsync();

        Assert.Equal(HttpStatusCode.BadRequest, (await AnswerAsync(student, course.McQuestionId, [])).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await AnswerAsync(student, course.TextQuestionId, textAnswer: "   ")).StatusCode);
    }

    [Fact]
    public async Task Answer_NonExistingQuestion_Returns404()
    {
        var (_, student, _) = await ArrangeAsync();

        var response = await AnswerAsync(student, 999999, [1]);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Answer_NotEnrolled_Returns403()
    {
        var (course, student, _) = await ArrangeAsync(enrolled: false);

        var response = await AnswerAsync(student, course.McQuestionId, [course.McCorrectOptionId]);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    // ---------- postęp kursanta ----------

    [Fact]
    public async Task SaveProgress_ScoreIsCalculatedByServer()
    {
        var (course, student, _) = await ArrangeAsync();
        await AnswerAsync(student, course.McQuestionId, [course.McCorrectOptionId]); // dobrze (+10)
        await AnswerAsync(student, course.TextQuestionId, textAnswer: "ls");         // źle

        // Próba "dopisania" sobie punktów polem score - serwer je ignoruje
        var response = await student.PostAsJsonAsync("/api/student/progress",
            new { courseId = course.CourseId, completedLessonOrderIndex = 1, score = 9999 });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(10, body.GetProperty("score").GetInt32());
        Assert.Equal(1, body.GetProperty("lastCompletedLessonId").GetInt32());
    }

    [Fact]
    public async Task SaveProgress_IsRestoredWhenCourseIsOpenedAgain()
    {
        var (course, student, _) = await ArrangeAsync();
        await AnswerAsync(student, course.McQuestionId, [course.McCorrectOptionId]);
        await student.PostAsJsonAsync("/api/student/progress", new { courseId = course.CourseId, completedLessonOrderIndex = 1 });

        var response = await student.GetAsync($"/api/student/course/{course.CourseId}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(1, body.GetProperty("lastCompletedLessonOrderIndex").GetInt32());
        Assert.Equal(10, body.GetProperty("score").GetInt32());
        Assert.Equal(1, body.GetProperty("answers").GetArrayLength());
    }

    [Fact]
    public async Task SaveProgress_DoesNotGoBackwards()
    {
        var (course, student, _) = await ArrangeAsync();

        await student.PostAsJsonAsync("/api/student/progress", new { courseId = course.CourseId, completedLessonOrderIndex = 2 });
        var response = await student.PostAsJsonAsync("/api/student/progress", new { courseId = course.CourseId, completedLessonOrderIndex = 1 });

        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(2, body.GetProperty("lastCompletedLessonId").GetInt32());
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(999)]
    public async Task SaveProgress_InvalidLessonNumber_Returns400(int lessonOrderIndex)
    {
        var (course, student, _) = await ArrangeAsync();

        var response = await student.PostAsJsonAsync("/api/student/progress",
            new { courseId = course.CourseId, completedLessonOrderIndex = lessonOrderIndex });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task SaveProgress_NotEnrolled_Returns403()
    {
        var (course, student, _) = await ArrangeAsync(enrolled: false);

        var response = await student.PostAsJsonAsync("/api/student/progress",
            new { courseId = course.CourseId, completedLessonOrderIndex = 1 });

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Summary_AfterFinishingCourse_ShowsResults()
    {
        var (course, student, _) = await ArrangeAsync();
        await AnswerAsync(student, course.McQuestionId, [course.McCorrectOptionId]);
        await AnswerAsync(student, course.TextQuestionId, textAnswer: "ls");
        await student.PostAsJsonAsync("/api/student/progress", new { courseId = course.CourseId, completedLessonOrderIndex = 2 });

        var body = await student.GetFromJsonAsync<JsonElement>($"/api/student/course/{course.CourseId}/summary");

        Assert.True(body.GetProperty("isCompleted").GetBoolean());
        Assert.Equal(2, body.GetProperty("totalLessons").GetInt32());
        Assert.Equal(2, body.GetProperty("questionCount").GetInt32());
        Assert.Equal(1, body.GetProperty("correctCount").GetInt32());
        Assert.Equal(10, body.GetProperty("score").GetInt32());
        Assert.Equal(20, body.GetProperty("maxScore").GetInt32());
        Assert.Equal(50, body.GetProperty("percentage").GetInt32());
        Assert.Equal(1, body.GetProperty("questionsToReview").GetArrayLength());
    }

    // ---------- kreator kursów (mentor) ----------

    private static object CourseDto(bool publish, string title, object[] blocks) => new
    {
        title,
        description = "Kurs z testów API",
        isPublished = publish,
        modules = new[]
        {
            new
            {
                title = "Moduł 1",
                orderIndex = 1,
                lessons = new[] { new { title = "Lekcja 1", orderIndex = 1, blocks } }
            }
        }
    };

    [Fact]
    public async Task SaveCourse_ValidCourse_IsPublished()
    {
        var mentor = await _factory.CreateUserAsync("Mentor");
        var title = $"Kurs z kreatora {Guid.NewGuid():N}"[..28];
        var dto = CourseDto(publish: true, title,
        [
            new { type = 0, orderIndex = 1, textContent = "Wstęp", videoUrl = "https://youtu.be/dQw4w9WgXcQ" },
            new
            {
                type = 1, orderIndex = 2, questionText = "Które polecenie usuwa plik?", questionType = "MultipleChoice",
                options = new[] { new { optionText = "rm", isCorrect = true }, new { optionText = "mv", isCorrect = false } }
            }
        ]);

        var response = await _factory.CreateClientFor(mentor).PostAsJsonAsync("/api/courses/save", dto);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains(title, await _factory.CreateClient().GetStringAsync("/api/courses/published"));

        // link do filmu zapisany jako bezpieczny adres embed
        var videoUrl = await _factory.WithDbAsync(db => db.LessonBlocks
            .Where(b => b.Lesson!.Course!.Title == title && b.VideoUrl != null)
            .Select(b => b.VideoUrl)
            .SingleAsync());
        Assert.Equal("https://www.youtube.com/embed/dQw4w9WgXcQ", videoUrl);
    }

    [Fact]
    public async Task SaveCourse_PublishWithUnanswerableQuestion_Returns400()
    {
        var mentor = await _factory.CreateUserAsync("Mentor");
        var dto = CourseDto(publish: true, "Kurs z błędem",
        [
            new
            {
                type = 1, orderIndex = 1, questionText = "Pytanie bez poprawnej odpowiedzi", questionType = "MultipleChoice",
                options = new[] { new { optionText = "a", isCorrect = false }, new { optionText = "b", isCorrect = false } }
            }
        ]);

        var response = await _factory.CreateClientFor(mentor).PostAsJsonAsync("/api/courses/save", dto);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("poprawną odpowiedź", await MessageAsync(response));
    }

    private static async Task<string> MessageAsync(HttpResponseMessage response)
    {
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return body.GetProperty("message").GetString() ?? "";
    }

    [Fact]
    public async Task SaveCourse_DraftMayBeIncomplete()
    {
        var mentor = await _factory.CreateUserAsync("Mentor");
        var dto = CourseDto(publish: false, "Szkic kursu",
        [
            new { type = 1, orderIndex = 1, questionText = "Niedokończone pytanie", questionType = "MultipleChoice" }
        ]);

        var response = await _factory.CreateClientFor(mentor).PostAsJsonAsync("/api/courses/save", dto);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task SaveCourse_NonYoutubeVideo_Returns400()
    {
        var mentor = await _factory.CreateUserAsync("Mentor");
        var dto = CourseDto(publish: false, "Kurs z obcym filmem",
        [
            new { type = 0, orderIndex = 1, videoUrl = "javascript:alert(document.cookie)" }
        ]);

        var response = await _factory.CreateClientFor(mentor).PostAsJsonAsync("/api/courses/save", dto);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("YouTube", await MessageAsync(response));
    }

    [Fact]
    public async Task SaveCourse_AsStudent_Returns403()
    {
        var student = await _factory.CreateUserAsync("User");
        var dto = CourseDto(publish: false, "Kurs kursanta", [new { type = 0, orderIndex = 1, textContent = "x" }]);

        var response = await _factory.CreateClientFor(student).PostAsJsonAsync("/api/courses/save", dto);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task SaveCourse_EditingSomeoneElsesCourse_Returns404()
    {
        var author = await _factory.CreateUserAsync("Mentor");
        var otherMentor = await _factory.CreateUserAsync("Mentor");
        var course = await TestData.SeedCourseAsync(_factory, author.Id);

        var response = await _factory.CreateClientFor(otherMentor).PostAsJsonAsync("/api/courses/save", new
        {
            id = course.CourseId,
            title = "Przejęty kurs",
            isPublished = false
        });

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }
}
