using System.ComponentModel.DataAnnotations;
using Backend.Validation;

namespace Backend.UnitTests;

/// <summary>Polityka haseł przy rejestracji i resecie hasła (PasswordPolicyAttribute).</summary>
public class PasswordPolicyAttributeTests
{
    private static ValidationResult? Validate(object? value) =>
        new PasswordPolicyAttribute().GetValidationResult(value, new ValidationContext(new object()));

    [Theory]
    [InlineData("Linuksiarz2026")]
    [InlineData("BezpieczneHaslo123")]
    [InlineData("Zażółćgęślą1")]          // polskie znaki liczą się jako litery
    [InlineData("Abcdefghijk1")]          // dokładnie 12 znaków
    public void StrongPassword_IsAccepted(string password)
    {
        Assert.Null(Validate(password)); // ValidationResult.Success == null
    }

    [Theory]
    [InlineData("Abcdefghij1")]           // 11 znaków
    [InlineData("linuksiarz2026")]        // brak dużej litery
    [InlineData("LINUKSIARZ2026")]        // brak małej litery
    [InlineData("Linuksiarzzzz")]         // brak cyfry
    [InlineData("")]
    public void WeakPassword_IsRejected(string password)
    {
        var result = Validate(password);

        Assert.NotNull(result);
        Assert.Contains("co najmniej 12 znaków", result!.ErrorMessage);
    }

    [Fact]
    public void PasswordLongerThan72Bytes_IsRejected()
    {
        // BCrypt bierze pod uwagę tylko 72 bajty - dłuższe hasło dałoby fałszywe poczucie bezpieczeństwa.
        var password = "Aa1" + new string('ą', 40); // 43 znaki, ale 83 bajty w UTF-8

        Assert.NotNull(Validate(password));
    }

    [Fact]
    public void PasswordOfExactly72Bytes_IsAccepted()
    {
        var password = "Aa1" + new string('x', 69); // 72 bajty

        Assert.Null(Validate(password));
    }

    [Fact]
    public void NullValue_IsLeftToRequiredAttribute()
    {
        Assert.Null(Validate(null));
    }
}
