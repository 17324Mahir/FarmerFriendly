import { useEffect, useState } from "react";
import { Problem } from "./Controls";
import { useAllPages, useRead } from "./data";

type CropOption = {
  cropId: string;
  cropName: string;
  grades: { gradeId: string; gradeCode: string }[];
};
type VehicleOption = { vehicleId: string | number; registration: string };
type DriverOption = { id: number; displayName: string };
type ProfileOption = { profileId: string | number; profileCode: string };

export function CropGradeFields({
  cropId,
  gradeId,
  onCropChange,
  onGradeChange,
  cropName,
  gradeCode,
  required = true,
}: {
  cropId: string;
  gradeId: string;
  onCropChange: (value: string) => void;
  onGradeChange: (value: string) => void;
  cropName?: string;
  gradeCode?: string;
  required?: boolean;
}) {
  const crops = useRead<CropOption[]>("/crops");
  const currentCrop = crops.data?.find((crop) => crop.cropId === cropId);
  const grades = currentCrop?.grades ?? [];
  const currentGrade = grades.some((grade) => grade.gradeId === gradeId);

  return (
    <>
      {crops.error && <Problem message={crops.error} retry={() => void crops.load()} />}
      <label>
        Crop
        <select
          name="crop"
          required={required}
          value={cropId}
          disabled={crops.loading && !crops.data}
          onChange={(event) => {
            onCropChange(event.target.value);
            onGradeChange("");
          }}
        >
          <option value="">{required ? "Choose a crop" : "All crops"}</option>
          {cropId && !currentCrop && (
            <option value={cropId}>Current crop: {cropName || `#${cropId}`}</option>
          )}
          {crops.data?.map((crop) => (
            <option key={crop.cropId} value={crop.cropId}>
              {crop.cropName}
            </option>
          ))}
        </select>
      </label>
      <label>
        Grade
        <select
          name="grade"
          required={required}
          value={gradeId}
          disabled={!cropId || (crops.loading && !crops.data)}
          onChange={(event) => onGradeChange(event.target.value)}
        >
          <option value="">{required ? "Choose a grade" : "All grades"}</option>
          {gradeId && !currentGrade && (
            <option value={gradeId}>Current grade: {gradeCode || `#${gradeId}`}</option>
          )}
          {grades.map((grade) => (
            <option key={grade.gradeId} value={grade.gradeId}>
              {grade.gradeCode}
            </option>
          ))}
        </select>
      </label>
    </>
  );
}

export function CropSelect({ name, value = "" }: { name: string; value?: string | number }) {
  const crops = useRead<CropOption[]>("/crops");
  const [selected, setSelected] = useState(String(value));
  useEffect(() => setSelected(String(value)), [value]);
  const available = crops.data?.some((crop) => crop.cropId === selected);

  return (
    <>
      {crops.error && <Problem message={crops.error} retry={() => void crops.load()} />}
      <label>
        Crop
        <select
          name={name}
          required
          value={selected}
          disabled={crops.loading && !crops.data}
          onChange={(event) => setSelected(event.target.value)}
        >
          <option value="">Choose a crop</option>
          {selected && !available && <option value={selected}>Current crop #{selected}</option>}
          {crops.data?.map((crop) => (
            <option key={crop.cropId} value={crop.cropId}>
              {crop.cropName}
            </option>
          ))}
        </select>
      </label>
    </>
  );
}

function ChoiceSelect({
  label,
  name,
  value,
  onChange,
  required,
  loading,
  error,
  retry,
  choices,
  currentLabel,
}: {
  label: string;
  name: string;
  value: string;
  onChange: (value: string) => void;
  required: boolean;
  loading: boolean;
  error: string;
  retry: () => void;
  choices: { id: string; label: string }[];
  currentLabel: string;
}) {
  const hasCurrent = choices.some((choice) => choice.id === value);
  return (
    <>
      {error && <Problem message={error} retry={retry} />}
      <label>
        {label}
        <select
          name={name}
          required={required}
          value={value}
          disabled={loading}
          onChange={(event) => onChange(event.target.value)}
        >
          <option value="">{required ? "Choose one" : "None"}</option>
          {value && !hasCurrent && <option value={value}>{currentLabel}</option>}
          {choices.map((choice) => (
            <option key={choice.id} value={choice.id}>
              {choice.label}
            </option>
          ))}
        </select>
      </label>
    </>
  );
}

function useSelectedValue(value?: string | number) {
  const [selected, setSelected] = useState(value == null ? "" : String(value));
  useEffect(() => {
    if (value !== undefined) setSelected(value == null ? "" : String(value));
  }, [value]);
  return [selected, setSelected] as const;
}

export function VehicleSelect({
  name = "vehicle",
  value,
}: {
  name?: string;
  value?: string | number;
}) {
  const vehicles = useAllPages<VehicleOption>("/vehicles");
  const [selected, setSelected] = useSelectedValue(value);

  return (
    <ChoiceSelect
      label="Vehicle"
      name={name}
      value={selected}
      onChange={setSelected}
      required
      loading={vehicles.loading || !!vehicles.error}
      error={vehicles.error}
      retry={() => void vehicles.load()}
      choices={(vehicles.data?.items ?? []).map((vehicle) => ({
        id: String(vehicle.vehicleId),
        label: vehicle.registration,
      }))}
      currentLabel={`Current vehicle #${selected}`}
    />
  );
}

export function DriverSelect({
  name = "driver",
  label = "Driver",
  value,
  required = false,
}: {
  name?: string;
  label?: string;
  value?: string | number;
  required?: boolean;
}) {
  const drivers = useAllPages<DriverOption>("/drivers");
  const [selected, setSelected] = useSelectedValue(value);

  return (
    <ChoiceSelect
      label={label}
      name={name}
      value={selected}
      onChange={setSelected}
      required={required}
      loading={drivers.loading || !!drivers.error}
      error={drivers.error}
      retry={() => void drivers.load()}
      choices={(drivers.data?.items ?? []).map((driver) => ({
        id: String(driver.id),
        label: driver.displayName,
      }))}
      currentLabel={`Current driver #${selected}`}
    />
  );
}

export function StorageProfileSelect({
  name = "profile",
  label = "Handling profile",
  value,
  onChange,
  required = true,
}: {
  name?: string;
  label?: string;
  value?: string | number;
  onChange?: (value: string) => void;
  required?: boolean;
}) {
  const profiles = useAllPages<ProfileOption>("/storage-profiles");
  const [localValue, setLocalValue] = useSelectedValue(value);
  const selected = value === undefined ? localValue : String(value);
  const update = (next: string) => {
    if (value === undefined) setLocalValue(next);
    onChange?.(next);
  };

  return (
    <ChoiceSelect
      label={label}
      name={name}
      value={selected}
      onChange={update}
      required={required}
      loading={profiles.loading || !!profiles.error}
      error={profiles.error}
      retry={() => void profiles.load()}
      choices={(profiles.data?.items ?? []).map((profile) => ({
        id: String(profile.profileId),
        label: profile.profileCode,
      }))}
      currentLabel={`Current profile #${selected}`}
    />
  );
}
