using HarvestBridge.BLL.Services.Logistics;
using HarvestBridge.BLL.Services.Sales.Planning;
using HarvestBridge.DAL.Model;
using HarvestBridge.DAL.Repositories;

namespace HarvestBridge.IntegrationTests.Logistics;

public sealed class StorageHandlingFactoryTests
{
    [Theory]
    [InlineData("VentilatedCrates", "Clean ventilated crates", true)]
    [InlineData("VentilatedCrates", "CLEAN CRATES", true)]
    [InlineData("VentilatedCrates", "Open sacks", false)]
    [InlineData("VentilatedCrates", "crateshadow", false)]
    [InlineData("VentilatedCrates", null, false)]
    [InlineData("CoveredDry", "Covered dry boxes", true)]
    [InlineData("CoveredDry", "dry uncovered boxes", false)]
    [InlineData("CoveredDry", "covered wet boxes", false)]
    public void Eligibility_requires_the_approved_crop_and_declared_packing(string kind, string? packing, bool expected)
    {
        var handler = StorageHandlingFactory.For(Profile(kind));
        Assert.Equal(expected, handler.Eligible(Lot(1, packing)));
        Assert.False(handler.Eligible(Lot(2, packing)));
    }

    [Fact]
    public void A_created_pair_keeps_its_profile_identity_and_crop_approval()
    {
        var profile = Profile("VentilatedCrates");
        var handler = StorageHandlingFactory.For(profile);
        profile.Id = 900;
        profile.CropId = 2;
        profile.FactoryKind = "CoveredDry";

        Assert.Equal(71L, handler.ProfileId);
        Assert.True(handler.Eligible(Lot(1, "Clean crates")));
        Assert.False(handler.Eligible(Lot(2, "Clean crates")));
        Assert.Contains(handler.Checklist, question => question.Contains("Ventilation"));
    }

    [Fact]
    public void An_exact_all_pass_checklist_accepts_answers_in_any_order()
    {
        var handler = StorageHandlingFactory.For(Profile("VentilatedCrates"));
        var answers = handler.Checklist.Reverse()
            .Select(question => new StorageChecklistAnswer(question, true)).ToArray();
        handler.Validate(answers);
    }

    [Fact]
    public void Wrong_factory_questions_and_missing_or_duplicated_answers_are_rejected()
    {
        var handler = StorageHandlingFactory.For(Profile("VentilatedCrates"));
        var valid = handler.Checklist.Select(question => new StorageChecklistAnswer(question, true)).ToArray();
        var other = StorageHandlingFactory.For(Profile("CoveredDry")).Checklist
            .Select(question => new StorageChecklistAnswer(question, true)).ToArray();

        foreach (var answers in new[] { other, valid.Take(2).ToArray(), new[] { valid[0], valid[0], valid[2] } })
        {
            var error = Assert.Throws<CommandException>(() => handler.Validate(answers));
            Assert.Equal(400, error.Status);
            Assert.Equal("invalid_intake_checklist", error.Code);
        }
    }

    [Fact]
    public void Failed_physical_inspection_is_a_state_conflict()
    {
        var handler = StorageHandlingFactory.For(Profile("CoveredDry"));
        var answers = handler.Checklist.Select((question, index) =>
            new StorageChecklistAnswer(question, index != 1)).ToArray();
        var error = Assert.Throws<CommandException>(() => handler.Validate(answers));
        Assert.Equal(409, error.Status);
        Assert.Equal("storage_intake_failed", error.Code);
    }

    [Theory]
    [InlineData(0L, 1L, 1, "VentilatedCrates")]
    [InlineData(71L, 0L, 1, "VentilatedCrates")]
    [InlineData(71L, 1L, 0, "VentilatedCrates")]
    [InlineData(71L, 1L, 1, "Unknown")]
    public void Unapproved_or_unsupported_profiles_fail_closed(long id, long cropId, int revision, string kind)
    {
        var error = Assert.Throws<CommandException>(() => StorageHandlingFactory.For(new StorageProfile
        {
            Id = id,
            ProviderId = 3,
            CropId = cropId,
            ProfileCode = "Test",
            Revision = revision,
            FactoryKind = kind
        }));
        Assert.Equal("storage_profile_unavailable", error.Code);
    }

    private static StorageProfile Profile(string kind) => new()
    {
        Id = 71,
        ProviderId = 3,
        CropId = 1,
        ProfileCode = "Tomatoes",
        Revision = 1,
        FactoryKind = kind
    };

    private static LotFacts Lot(long cropId, string? packing) => new(
        11, 1, 101, "Test farm", cropId, 1, 400000, 100m, "CashOnDelivery", null,
        "Test gate", At(8), At(12), "Published", 1, packing);

    private static DateTime At(int hour) => new(2030, 1, 10, hour, 0, 0, DateTimeKind.Utc);
}