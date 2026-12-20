
using System.Text.RegularExpressions;
using HarvestBridge.BLL.Services.Sales.Planning;
using HarvestBridge.DAL.Model;
using HarvestBridge.DAL.Repositories;

namespace HarvestBridge.BLL.Services.Logistics;

public sealed record StorageChecklistAnswer(string Question, bool Passed);

public interface IStorageEligibility
{
    long ProfileId { get; }
    bool Allows(LotFacts lot);
}

public interface IStorageIntakeChecklist
{
    long ProfileId { get; }
    IReadOnlyList<string> Questions { get; }
    void Validate(IReadOnlyList<StorageChecklistAnswer> answers);
}

public interface IStorageHandling
{
    long ProfileId { get; }
    IReadOnlyList<string> Checklist { get; }
    bool Eligible(LotFacts lot);
    void Validate(IReadOnlyList<StorageChecklistAnswer> answers);
}

public static class StorageHandlingFactory
{
    public static IStorageHandling For(StorageProfile profile)
    {
        if (profile.Id <= 0 || profile.CropId <= 0 || profile.Revision <= 0)
            throw new CommandException(409, "storage_profile_unavailable", "Use a saved, approved storage profile version.");

        StorageProfileFactory factory = profile.FactoryKind switch
        {
            "VentilatedCrates" => new VentilatedCratesFactory(),
            "CoveredDry" => new CoveredDryFactory(),
            _ => throw new CommandException(409, "storage_profile_unavailable", "The storage profile factory is not supported.")
        };

        return new StorageHandling(factory.CreateEligibility(profile), factory.CreateChecklist(profile));
    }

    private sealed class StorageHandling : IStorageHandling
    {
        private readonly IStorageEligibility eligibility;
        private readonly IStorageIntakeChecklist intake;

        internal StorageHandling(IStorageEligibility eligibility, IStorageIntakeChecklist intake)
        {
            if (eligibility.ProfileId != intake.ProfileId)
                throw new InvalidOperationException("Storage products must come from the same profile version.");
            this.eligibility = eligibility;
            this.intake = intake;
        }

        public long ProfileId => eligibility.ProfileId;
        public IReadOnlyList<string> Checklist => intake.Questions;
        public bool Eligible(LotFacts lot) => eligibility.Allows(lot);
        public void Validate(IReadOnlyList<StorageChecklistAnswer> answers) => intake.Validate(answers);
    }

    private abstract class StorageProfileFactory
    {
        internal abstract IStorageEligibility CreateEligibility(StorageProfile profile);
        internal abstract IStorageIntakeChecklist CreateChecklist(StorageProfile profile);
    }

    private sealed class VentilatedCratesFactory : StorageProfileFactory
    {
        internal override IStorageEligibility CreateEligibility(StorageProfile profile) =>
            new DeclaredPackingEligibility(profile.Id, profile.CropId, ["crates"]);

        internal override IStorageIntakeChecklist CreateChecklist(StorageProfile profile) =>
            new IntakeChecklist(profile.Id,
            [
                "Crates are clean, intact, and suitable for the approved crop.",
                "Ventilation openings are clear and the stack allows airflow.",
                "The arriving crop and packing match the booked profile."
            ]);
    }

    private sealed class CoveredDryFactory : StorageProfileFactory
    {
        internal override IStorageEligibility CreateEligibility(StorageProfile profile) =>
            new DeclaredPackingEligibility(profile.Id, profile.CropId, ["covered", "dry"]);

        internal override IStorageIntakeChecklist CreateChecklist(StorageProfile profile) =>
            new IntakeChecklist(profile.Id,
            [
                "The packing is covered, dry, and intact.",
                "The bay is dry and the load is protected from ground moisture.",
                "The arriving crop and packing match the booked profile."
            ]);
    }

    private sealed class DeclaredPackingEligibility : IStorageEligibility
    {
        private readonly long cropId;
        private readonly string[] packingWords;

        internal DeclaredPackingEligibility(long profileId, long cropId, string[] packingWords)
        {
            ProfileId = profileId;
            this.cropId = cropId;
            this.packingWords = packingWords;
        }

        public long ProfileId { get; }

        public bool Allows(LotFacts lot)
        {
            if (lot.CropId != cropId || string.IsNullOrWhiteSpace(lot.PackingDetails)) return false;

            var words = Regex.Matches(lot.PackingDetails, "[A-Za-z]+")
                .Select(match => match.Value)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            return packingWords.All(words.Contains);
        }
    }

    private sealed class IntakeChecklist : IStorageIntakeChecklist
    {
        internal IntakeChecklist(long profileId, string[] questions)
        {
            ProfileId = profileId;
            Questions = Array.AsReadOnly(questions);
        }

        public long ProfileId { get; }
        public IReadOnlyList<string> Questions { get; }

        public void Validate(IReadOnlyList<StorageChecklistAnswer> answers)
        {
            if (answers is null || answers.Count != Questions.Count ||
                answers.Any(answer => answer is null || string.IsNullOrWhiteSpace(answer.Question)) ||
                answers.Select(answer => answer.Question).Distinct(StringComparer.Ordinal).Count() != Questions.Count ||
                Questions.Any(question => !answers.Any(answer => answer.Question == question)))
                throw new CommandException(400, "invalid_intake_checklist", "Answer every question from the booked profile exactly once.");

            if (answers.Any(answer => !answer.Passed))
                throw new CommandException(409, "storage_intake_failed", "The load did not pass the booked storage profile checklist.");
        }
    }
}
