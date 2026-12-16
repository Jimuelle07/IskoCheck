using IskoCheck.Web.Models;
using IskoCheck.Web.Services;
using IskoCheck.Web.Services.Suspensions;

public class SuspensionClassifierTests
{
    /// <summary>Manila wall-clock time expressed as the equivalent UTC instant (UTC+8, no DST).</summary>
    private static DateTime Manila(int year, int month, int day, int hour, int minute) =>
        new DateTime(year, month, day, hour, minute, 0, DateTimeKind.Utc).AddHours(-8);

    private static readonly DateTime PublishDay = Manila(2026, 10, 29, 10, 0);

    private const string PupLink = "https://www.pup.edu.ph/announcements/2026/10/30";

    private static SuspensionKeywords ConfiguredKeywords() => new()
    {
        Suspension = ["suspension", "suspended", "suspends", "walang pasok", "no classes"],
        Area = ["Manila", "Metro Manila", "NCR", "nationwide", "PUP", "Sta. Mesa"],
        Level = ["all levels", "college", "tertiary", "government work", "work in government"]
    };

    private static SuspensionClassifier Classifier() => new(ConfiguredKeywords());

    private static SuspensionClassification Classify(
        string text,
        SuspensionSource source = SuspensionSource.Pup,
        DateTime? publishedAt = null,
        string link = "https://example.com/announce") =>
        Classifier().Classify(text, link, publishedAt ?? PublishDay, source);

    [Test]
    public void Classifier_PupManilaSuspension_Detected()
    {
        var result = Classifier().Classify(
            "PUP Manila suspends classes, work on Oct 30", PupLink, PublishDay, SuspensionSource.Pup);

        Assert.That(result.IsSuspension, Is.True);
        Assert.That(result.Type, Is.EqualTo(SuspensionType.ClassesAndWork));
        Assert.That(result.ExternalId, Is.EqualTo("d758a180456904aeef042bd299b9072cd0b8f399ab60e4914b7dbd9383386164"));
        Assert.That(result.EffectiveDay, Is.EqualTo(new DateOnly(2026, 10, 30)));
        Assert.That(result.StartsAtUtc, Is.EqualTo(new DateTime(2026, 10, 29, 16, 0, 0, DateTimeKind.Utc)));
        Assert.That(result.EndsAtUtc, Is.EqualTo(new DateTime(2026, 10, 30, 16, 0, 0, DateTimeKind.Utc)));
    }

    [Test]
    public void Classifier_DepEdWithoutLevelTerm_NotSuspension()
    {
        var withoutLevel = Classify("DepEd suspends classes in Manila", SuspensionSource.DepEd);
        var withLevel = Classify("DepEd suspends classes in Manila at all levels", SuspensionSource.DepEd);

        Assert.That(withoutLevel.IsSuspension, Is.False);
        Assert.That(withLevel.IsSuspension, Is.True);
    }

    [Test]
    public void Classifier_TomorrowKeyword_SetsNextServiceDay()
    {
        var result = Classify("PUP Manila: walang pasok tomorrow");

        Assert.That(result.IsSuspension, Is.True);
        Assert.That(result.EffectiveDay, Is.EqualTo(new DateOnly(2026, 10, 30)));
        Assert.That(result.StartsAtUtc, Is.EqualTo(new DateTime(2026, 10, 29, 16, 0, 0, DateTimeKind.Utc)));
        Assert.That(result.EndsAtUtc, Is.EqualTo(new DateTime(2026, 10, 30, 16, 0, 0, DateTimeKind.Utc)));
    }

    [Test]
    public void Classifier_NoSuspensionTerm_NotSuspension()
    {
        var result = Classify("Manila offices at all levels", SuspensionSource.DepEd);

        Assert.That(result.IsSuspension, Is.False);
    }

    [Test]
    public void Classifier_NoAreaTerm_NotSuspension()
    {
        var result = Classify("Classes suspended in Cebu");

        Assert.That(result.IsSuspension, Is.False);
    }

    [Test]
    public void Classifier_PupWithoutLevelTerm_Detected()
    {
        var result = Classify("PUP suspends classes");

        Assert.That(result.IsSuspension, Is.True);
    }

    [Test]
    public void Classifier_MalacanangWithoutLevelTerm_NotSuspension()
    {
        var result = Classify("Palace suspends classes in Manila", SuspensionSource.Malacanang);

        Assert.That(result.IsSuspension, Is.False);
    }

    [Test]
    public void Classifier_WorkOnly_SetsWork()
    {
        var result = Classify("PUP suspends work in Manila");

        Assert.That(result.Type, Is.EqualTo(SuspensionType.Work));
    }

    [Test]
    public void Classifier_ClassesAndWorkBoth_SetsClassesAndWork()
    {
        var result = Classify("PUP Manila suspends classes and work");

        Assert.That(result.Type, Is.EqualTo(SuspensionType.ClassesAndWork));
    }

    [Test]
    public void Classifier_NeitherTypeTerm_SetsClasses()
    {
        var result = Classify("Walang pasok in Manila");

        Assert.That(result.Type, Is.EqualTo(SuspensionType.Classes));
    }

    [Test]
    public void Classifier_SingularClassWord_SetsClasses()
    {
        var result = Classify("Class suspension in Manila");

        Assert.That(result.Type, Is.EqualTo(SuspensionType.Classes));
    }

    [Test]
    public void Classifier_ClassWordInsideOtherWord_NotClasses()
    {
        var result = Classify("PUP suspends work in Manila; classroom activities cancelled");

        Assert.That(result.Type, Is.EqualTo(SuspensionType.Work));
    }

    [Test]
    public void Classifier_LevelPhraseWorkCounts_ClassesAndWork()
    {
        var result = Classify(
            "DepEd suspension in Manila: all levels, classes and government work",
            SuspensionSource.DepEd);

        Assert.That(result.IsSuspension, Is.True);
        Assert.That(result.Type, Is.EqualTo(SuspensionType.ClassesAndWork));
    }

    [Test]
    public void Classifier_BukasKeyword_SetsNextServiceDay()
    {
        var result = Classify("Walang pasok bukas sa Manila");

        Assert.That(result.EffectiveDay, Is.EqualTo(new DateOnly(2026, 10, 30)));
    }

    [Test]
    public void Classifier_ExplicitNextDayDate_BeatsPublishDay()
    {
        var abbreviated = Classify("Classes suspended in Manila on Oct 30");
        var full = Classify("Classes suspended in Manila on October 30");

        Assert.That(abbreviated.EffectiveDay, Is.EqualTo(new DateOnly(2026, 10, 30)));
        Assert.That(full.EffectiveDay, Is.EqualTo(new DateOnly(2026, 10, 30)));
    }

    [Test]
    public void Classifier_ExplicitDateOtherThanNextDay_KeepsPublishDay()
    {
        var result = Classify("Classes suspended in Manila on Nov 5");

        Assert.That(result.EffectiveDay, Is.EqualTo(new DateOnly(2026, 10, 29)));
    }

    [Test]
    public void Classifier_MatchingIsCaseInsensitive()
    {
        var upperTitle = Classify("SUSPENSION ANNOUNCED FOR MANILA");
        var upperKeywordLists = new SuspensionClassifier(new SuspensionKeywords
        {
            Suspension = ["SUSPENSION"],
            Area = ["MANILA"],
            Level = ["COLLEGE"]
        }).Classify("suspension announced for manila", "https://example.com/case", PublishDay, SuspensionSource.Pup);

        Assert.That(upperTitle.IsSuspension, Is.True);
        Assert.That(upperKeywordLists.IsSuspension, Is.True);
    }

    [Test]
    public void Classifier_RemovedKeyword_NotSuspension()
    {
        var keywords = ConfiguredKeywords();
        var withList = new SuspensionClassifier(keywords)
            .Classify("Classes suspended in Manila", "https://example.com/k", PublishDay, SuspensionSource.Pup);

        var withoutAreaKeyword = ConfiguredKeywords();
        withoutAreaKeyword.Area.RemoveAll(term => term.Equals("Manila", StringComparison.OrdinalIgnoreCase));
        var withoutList = new SuspensionClassifier(withoutAreaKeyword)
            .Classify("Classes suspended in Manila", "https://example.com/k", PublishDay, SuspensionSource.Pup);

        Assert.That(withList.IsSuspension, Is.True);
        Assert.That(withoutList.IsSuspension, Is.False);
    }

    [Test]
    public void Classifier_SameLinkTwice_SameExternalId()
    {
        var first = Classify("Classes suspended in Manila");
        var second = Classify("Classes suspended in Manila");

        Assert.That(second.ExternalId, Is.EqualTo(first.ExternalId));
        Assert.That(first.ExternalId.Length, Is.EqualTo(64));
    }
}