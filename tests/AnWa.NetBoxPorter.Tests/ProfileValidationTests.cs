using AnWa.NetBoxPorter.Core.Profiles;
using AnWa.NetBoxPorter.Core.Security;

namespace AnWa.NetBoxPorter.Tests;

public sealed class ProfileValidationTests
{
    [Theory]
    [InlineData("https://netbox.example.com", "https://netbox.example.com/")]
    [InlineData("https://netbox.example.com/", "https://netbox.example.com/")]
    [InlineData("https://netbox.example.com/api/", "https://netbox.example.com/")]
    [InlineData("https://NetBox.Example.com:8443/api", "https://netbox.example.com:8443/")]
    [InlineData("http://10.10.1.30:8000", "http://10.10.1.30:8000/")]
    [InlineData("https://example.com/netbox/", "https://example.com/netbox")]
    [InlineData("https://example.com/netbox/api", "https://example.com/netbox")]
    [InlineData("  https://netbox.example.com  ", "https://netbox.example.com/")]
    public void UrlIsNormalized(string input, string expected)
    {
        Assert.Equal(expected, ProfileValidation.NormalizeUrl(input).ToString());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("netbox.example.com")]
    [InlineData("ftp://netbox.example.com")]
    [InlineData("https://netbox.example.com/?q=1")]
    [InlineData("https://netbox.example.com/#top")]
    [InlineData("https://user:pass@netbox.example.com")]
    public void InvalidUrlsAreRejected(string? input)
    {
        Assert.Throws<ProfileException>(() => ProfileValidation.NormalizeUrl(input));
    }

    [Theory]
    [InlineData("lab", "lab")]
    [InlineData(" prod-1 ", "prod-1")]
    [InlineData("home.test_2", "home.test_2")]
    public void ValidNamesAreTrimmed(string input, string expected)
    {
        Assert.Equal(expected, ProfileValidation.NormalizeName(input));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("with space")]
    [InlineData("umlaut-ä")]
    [InlineData("slash/name")]
    public void InvalidNamesAreRejected(string? input)
    {
        Assert.Throws<ProfileException>(() => ProfileValidation.NormalizeName(input));
    }

    [Fact]
    public void NameLongerThan64CharactersIsRejected()
    {
        Assert.Throws<ProfileException>(() => ProfileValidation.NormalizeName(new string('a', 65)));
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData(1, 1)]
    [InlineData(3600, 3600)]
    public void ValidTimeoutsAreKept(int? input, int? expected)
    {
        Assert.Equal(expected, ProfileValidation.NormalizeTimeout(input));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    [InlineData(3601)]
    public void InvalidTimeoutsAreRejected(int input)
    {
        Assert.Throws<ProfileException>(() => ProfileValidation.NormalizeTimeout(input));
    }

    [Fact]
    public void MissingCaCertificateIsRejected()
    {
        Assert.Throws<ProfileException>(() => ProfileValidation.NormalizeCaCertificatePath(@"Z:\does\not\exist.pem"));
        Assert.Null(ProfileValidation.NormalizeCaCertificatePath("  "));
    }

    [Fact]
    public void PlainHttpIsWarned()
    {
        var profile = new ConnectionProfile("home", new Uri("http://10.10.1.30:8000"), "x", TokenScheme.Legacy);

        Assert.Contains(ProfileValidation.Warnings(profile), w => w.Contains("unverschlüsselt", StringComparison.Ordinal));
    }

    [Fact]
    public void DisabledCertificateValidationIsWarned()
    {
        var profile = new ConnectionProfile("lab", new Uri("https://netbox.lab"), "x", TokenScheme.V2, SkipCertificateValidation: true);

        Assert.Contains(ProfileValidation.Warnings(profile), w => w.Contains("nicht geprüft", StringComparison.Ordinal));
    }

    [Fact]
    public void SecureProfileHasNoWarnings()
    {
        var profile = new ConnectionProfile("prod", new Uri("https://netbox.example.com"), "x", TokenScheme.V2);

        Assert.Empty(ProfileValidation.Warnings(profile));
        Assert.Equal(TimeSpan.FromSeconds(ConnectionProfile.DefaultTimeoutSeconds), profile.Timeout);
    }
}
