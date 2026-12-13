using AwesomeAssertions;
using CsCheck;
using Nullean.Entities.CsCheck;
using Nullean.Entities.Examples.Healthcare.PatientRecord;

namespace Nullean.Entities.Examples.Tests.Healthcare;

public class PatientRecordTests
{
	// ── Fixtures ──────────────────────────────────────────────────────────────

	private static PatientDemographics Demographics() => new("P001", "Alice Smith", new DateOnly(1980, 6, 15), BloodType.APositive);

	private static Medication Aspirin() => new("Aspirin", 100, DosageUnit.Mg, Frequency.Daily, DateOnly.FromDateTime(DateTime.UtcNow));

	private static Medication Ibuprofen() => new("Ibuprofen", 400, DosageUnit.Mg, Frequency.ThreeTimesDaily, DateOnly.FromDateTime(DateTime.UtcNow));

	private static Allergy AspirinAllergy() => new("Aspirin", AllergySeverity.Severe);

	private static LabResult NormalGlucose() => new("Glucose", 5.5, "mmol/L", 3.9, 6.1, DateTimeOffset.UtcNow);

	private static VitalSigns NormalVitals() => new(70, 170, 120, 80, 72, 16, 36.8, DateTimeOffset.UtcNow);

	private static PatientRecord HealthyOutpatient() => new(Demographics(), PatientStatus.Outpatient, [Aspirin()], [], [NormalGlucose()], [NormalVitals()], []);

	// ── Level 1: per-entity constraints ───────────────────────────────────────

	[Test]
	public void Medication_valid_has_no_violations()
	{
		MedicationConstraints.All.Validate(Aspirin()).Should().BeEmpty();
	}

	[Test]
	public void Medication_empty_drug_name_is_invalid()
	{
		var med = new Medication("", 100, DosageUnit.Mg, Frequency.Daily, DateOnly.FromDateTime(DateTime.UtcNow));
		var violations = MedicationConstraints.All.Validate(med);
		violations.Should().ContainSingle(v => v.ConstraintId == "drug-name-not-empty");
	}

	[Test]
	public void Medication_zero_dose_is_invalid()
	{
		var med = new Medication("Aspirin", 0, DosageUnit.Mg, Frequency.Daily, DateOnly.FromDateTime(DateTime.UtcNow));
		MedicationConstraints.All.Validate(med).Should().ContainSingle(v => v.ConstraintId == "dose-positive");
	}

	[Test]
	public void Medication_discontinuation_before_prescription_is_invalid()
	{
		var today = DateOnly.FromDateTime(DateTime.UtcNow);
		var med = new Medication("Aspirin", 100, DosageUnit.Mg, Frequency.Daily, today, today.AddDays(-1));
		MedicationConstraints.All.Validate(med).Should().ContainSingle(v => v.ConstraintId == "discontinuation-after-prescription");
	}

	[Test]
	public void LabResult_inverted_reference_range_is_invalid()
	{
		var lab = new LabResult("Glucose", 5.5, "mmol/L", 10.0, 3.9, DateTimeOffset.UtcNow);
		LabResultConstraints.All.Validate(lab).Should().ContainSingle(v => v.ConstraintId == "reference-range-valid");
	}

	[Test]
	public void VitalSigns_valid_has_no_violations()
	{
		VitalSignsConstraints.All.Validate(NormalVitals()).Should().BeEmpty();
	}

	[Test]
	public void VitalSigns_systolic_below_diastolic_is_invalid()
	{
		var transposed = NormalVitals() with { SystolicBp = 70, DiastolicBp = 120 };
		VitalSignsConstraints.All.Validate(transposed).Should().ContainSingle(v => v.ConstraintId == "systolic-above-diastolic");
	}

	[Test]
	public void VitalSigns_implausible_heart_rate_is_invalid()
	{
		var bad = NormalVitals() with { HeartRateBpm = 5 };
		VitalSignsConstraints.All.Validate(bad).Should().ContainSingle(v => v.ConstraintId == "heart-rate-plausible");
	}

	// ── Level 2: aggregate collection rules ───────────────────────────────────

	[Test]
	public void Aggregate_valid_outpatient_has_no_violations()
	{
		PatientRecordConstraints.All.Validate(HealthyOutpatient()).Should().BeEmpty();
	}

	[Test]
	public void Aggregate_invalid_medication_surfaces_with_its_position()
	{
		var badMed = new Medication("", 0, DosageUnit.Mg, Frequency.Daily, DateOnly.FromDateTime(DateTime.UtcNow));
		var record = HealthyOutpatient() with { ActiveMedications = [badMed] };

		var violations = PatientRecordConstraints.All.Validate(record);

		violations.Should().NotBeEmpty();
		violations.Should().AllSatisfy(v => v.Member.Should().Be("ActiveMedications[0]"));
		violations.Select(v => v.NestedConstraintId).Should().Contain("dose-positive");
	}

	[Test]
	public void Aggregate_duplicate_active_medication_is_invalid()
	{
		var record = HealthyOutpatient() with { ActiveMedications = [Aspirin(), Aspirin()] };

		PatientRecordConstraints.All.Validate(record).Should().ContainSingle(v => v.ConstraintId == "no-duplicate-active-medications");
	}

	// ── Level 3: cross-entity constraint ─────────────────────────────────────

	[Test]
	public void Aggregate_medication_matching_allergen_is_invalid()
	{
		var record = HealthyOutpatient() with { Allergies = [AspirinAllergy()] };

		var violations = PatientRecordConstraints.All.Validate(record);

		violations.Should().ContainSingle(v => v.ConstraintId == "no-allergic-medications");
		violations.Single(v => v.ConstraintId == "no-allergic-medications").Message.Should().Contain("Aspirin");
	}

	[Test]
	public void Aggregate_discontinuing_allergenic_drug_clears_the_violation()
	{
		var record = HealthyOutpatient() with { Allergies = [AspirinAllergy()] };

		var stopped = record.Discontinue("Aspirin");

		PatientRecordConstraints.All.Validate(stopped).Should().NotContain(v => v.ConstraintId == "no-allergic-medications");
	}

	[Test]
	public void Aggregate_non_overlapping_allergen_does_not_trigger_cross_entity_rule()
	{
		var penicillinAllergy = new Allergy("Penicillin", AllergySeverity.LifeThreatening);
		var record = HealthyOutpatient() with { Allergies = [penicillinAllergy] };

		PatientRecordConstraints.All.Validate(record).Should().NotContain(v => v.ConstraintId == "no-allergic-medications");
	}

	// ── Channel: mutations are guarded ────────────────────────────────────────

	[Test]
	public void Channel_Applied_on_adding_a_non_allergenic_medication()
	{
		var channel = ConstrainedValue.For(HealthyOutpatient()).Enforce(PatientRecordConstraints.All);

		channel.ApplyDetailed(r => r.AddMedication(Ibuprofen())).Should().BeOfType<ApplyOutcome<PatientRecord>.Applied>();
	}

	[Test]
	public void Channel_Failure_when_adding_a_medication_matching_an_allergen()
	{
		var record = HealthyOutpatient() with { Allergies = [AspirinAllergy()] };
		var channel = ConstrainedValue.For(record).Enforce(PatientRecordConstraints.All);

		// Aspirin is already in the record, but allergy was added via 'with' — adding Aspirin again
		// would also fail; here we test that the existing record with the conflict fails on Apply.
		var result = channel.ApplyDetailed(
			r => r.AddMedication(new Medication("Aspirin", 500, DosageUnit.Mg, Frequency.TwiceDaily, DateOnly.FromDateTime(DateTime.UtcNow)))
		);

		result.Should().BeOfType<ApplyOutcome<PatientRecord>.Failure>();
		channel.Current.Should().Be(record); // unchanged
	}

	[Test]
	public void Channel_Failure_on_invalid_status_transition()
	{
		var discharged = HealthyOutpatient() with { Status = PatientStatus.Discharged };
		var channel = ConstrainedValue.For(discharged).Enforce(PatientRecordStepConstraints.StatusChangeStep);

		// Discharged → Admitted is not allowed
		channel.ApplyDetailed(r => r.Admit()).Should().BeOfType<ApplyOutcome<PatientRecord>.Failure>();
	}

	[Test]
	public void Channel_Applied_on_Outpatient_to_Admitted()
	{
		var channel = ConstrainedValue.For(HealthyOutpatient()).Enforce(PatientRecordStepConstraints.StatusChangeStep);

		channel.ApplyDetailed(r => r.Admit()).Should().BeOfType<ApplyOutcome<PatientRecord>.Applied>();
	}

	// ── CsCheck properties ────────────────────────────────────────────────────

	[Test]
	public void Property_valid_medications_always_pass_per_entity_constraints()
	{
		// Gen.Int guarantees a unique non-empty non-whitespace drug name.
		// Gen.Int cast to double avoids Gen.Double's internal Where filter.
		var genMed = Gen.Select(
			Gen.Int[1, 10000].Select(i => $"Drug{i}"),
			Gen.Int[1, 1000].Select(d => (double)d),
			(name, dose) => new Medication(name, dose, DosageUnit.Mg, Frequency.Daily, DateOnly.FromDateTime(DateTime.UtcNow))
		);

		genMed.ShouldSatisfy(MedicationConstraints.All);
	}

	[Test]
	public void Property_valid_vitals_always_pass_per_entity_constraints()
	{
		// All ranges chosen to satisfy the plausibility bounds in VitalSignsConstraints.
		var genVitals = Gen.Select(Gen.Int[1, 499].Select(v => (double)v), Gen.Int[31, 279].Select(
			v => (double)v
		), Gen.Int[21, 299], Gen.Int[5, 79], Gen.Int[0, 19].Select(v => 25.0 + v), (weight, height, hr, rr, temp) =>
		{
			var systolic = Gen.Int[81, 220].Single();
			var diastolic = Gen.Int[40, systolic - 1].Single();
			return new VitalSigns(weight, height, systolic, diastolic, hr, rr, temp, DateTimeOffset.UtcNow);
		});

		genVitals.ShouldSatisfy(VitalSignsConstraints.All);
	}

	[Test]
	public void Mutant_zero_dose_always_fails_per_entity_check()
	{
		var act =
			() => Gen
				.Int[1, 10000]
				.Select(i => new Medication($"Drug{i}", 0, DosageUnit.Mg, Frequency.Daily, DateOnly.FromDateTime(DateTime.UtcNow)))
				.ShouldSatisfy(MedicationConstraints.All);
		act.Should().Throw<Exception>();
	}

	[Test]
	public void Mutant_cross_entity_allergy_conflict_always_fails_aggregate_check()
	{
		// Build records where the medication and allergen match: must always produce a violation.
		var act =
			() => Gen
				.Int[1, 10000]
				.Select(i => $"Drug{i}")
				.Select(drug =>
				{
					var med = new Medication(drug, 100, DosageUnit.Mg, Frequency.Daily, DateOnly.FromDateTime(DateTime.UtcNow));
					return HealthyOutpatient() with { ActiveMedications = [med], Allergies = [new Allergy(drug, AllergySeverity.Severe)] };
				})
				.ShouldSatisfy(PatientRecordConstraints.All);

		act.Should().Throw<Exception>();
	}

	// AutoBogus cannot build a plausible PatientRecord (vitals, lab ranges), so the start is the hand-made fixture, and the
	// argument values are real: a random drug name would never meet the allergy or duplicate rules.
	[Test]
	public void AutoTest_enforced_patient_records_never_hold_an_allergenic_duplicate_or_implausible_entry() =>
		PatientRecordConstraints
			.Instance
			.Spec(HealthyOutpatient())
			.Domain(Ibuprofen(), Aspirin())
			.Domain(AspirinAllergy(), new Allergy("Penicillin", AllergySeverity.LifeThreatening))
			.Domain(NormalVitals())
			.Domain(NormalGlucose())
			.Domain("Aspirin")
			.Enforced()
			.Exhaustive();
}
