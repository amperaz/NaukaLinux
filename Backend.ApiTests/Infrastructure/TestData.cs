using Backend.Models;

namespace Backend.ApiTests.Infrastructure;

/// <summary>Identyfikatory przygotowanego kursu, potrzebne w testach.</summary>
public sealed record SeededCourse(
    int CourseId,
    string Title,
    int McQuestionId,
    int McCorrectOptionId,
    int McWrongOptionId,
    int TextQuestionId);

public static class TestData
{
    /// <summary>
    /// Kurs: 1 moduł, 2 lekcje (OrderIndex 1 i 2).
    /// Lekcja 1: pytanie wielokrotnego wyboru (ls = dobrze, cd = źle) i pytanie tekstowe (pwd).
    /// Lekcja 2: sam tekst. Razem 2 pytania = maksymalnie 20 punktów.
    /// </summary>
    public static Task<SeededCourse> SeedCourseAsync(NaukaLinuxApiFactory factory, int mentorId, bool published = true) =>
        factory.WithDbAsync(async db =>
        {
            var course = new Course
            {
                Title = $"Podstawy Linuksa {Guid.NewGuid():N}"[..26],
                Description = "Kurs przygotowany do testów API",
                MentorId = mentorId,
                isPublished = published
            };

            var module = new CourseModule { Title = "Moduł 1: Terminal", Order = 1, Course = course };
            course.Modules.Add(module);

            var lesson1 = new Lesson { Title = "Nawigacja po katalogach", OrderIndex = 1, Course = course, CourseModule = module };
            var lesson2 = new Lesson { Title = "Praca z plikami", OrderIndex = 2, Course = course, CourseModule = module };
            course.Lessons.Add(lesson1);
            course.Lessons.Add(lesson2);

            var correctOption = new QuizOption { OptionText = "ls", IsCorrect = true };
            var wrongOption = new QuizOption { OptionText = "cd", IsCorrect = false };
            var mcQuestion = new LessonBlock
            {
                Type = 1,
                OrderIndex = 1,
                QuestionText = "Które polecenie wyświetla zawartość katalogu?",
                QuestionType = QuestionType.MultipleChoice,
                Options = { correctOption, wrongOption }
            };
            var textQuestion = new LessonBlock
            {
                Type = 1,
                OrderIndex = 2,
                QuestionText = "Jakim poleceniem sprawdzisz bieżący katalog?",
                QuestionType = QuestionType.TextAnswer,
                Options = { new QuizOption { OptionText = "pwd", IsCorrect = true } }
            };
            lesson1.Blocks.Add(mcQuestion);
            lesson1.Blocks.Add(textQuestion);
            lesson2.Blocks.Add(new LessonBlock { Type = 0, OrderIndex = 1, TextContent = "W Linuksie wszystko jest plikiem." });

            db.Courses.Add(course);
            await db.SaveChangesAsync();

            return new SeededCourse(course.Id, course.Title, mcQuestion.Id, correctOption.Id, wrongOption.Id, textQuestion.Id);
        });

    public static Task EnrollAsync(NaukaLinuxApiFactory factory, int userId, int courseId) =>
        factory.WithDbAsync(async db =>
        {
            db.CourseEnrollments.Add(new CourseEnrollment { UserId = userId, CourseId = courseId });
            await db.SaveChangesAsync();
        });
}
