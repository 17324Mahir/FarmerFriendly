import { useState } from "react";
import { Plus } from "lucide-react";
import { Action, Field, Ledger, List, Panel, Read, Reload, Weight } from "../shared/Controls";
import { grams, kg, required, text, useList, words } from "../shared/data";
import { CropSelect } from "../shared/ReferenceSelects";

type Provider = { providerId: string; name: string; kind: string };
type Vehicle = {
    vehicleId: string;
    registration: string;
    ratedGrossG: string;
    ratedCrates: number;
};
type Profile = {
    profileId: string;
    providerId: string;
    cropId: string;
    profileCode: string;
    revision: number;
    factoryKind: string;
};

function ProviderChoice() {
    const providers = useList<Provider>("/providers");
    return (
        <Read resource={providers}>
            {(page) => (
                <label>
                    Provider
                    <select name="provider" required>
                        {page.items.map((p) => (
                            <option key={p.providerId} value={p.providerId}>
                                {p.name}
                            </option>
                        ))}
                    </select>
                </label>
            )}
        </Read>
    );
}

function NewButton({ label, open }: { label: string; open: () => void }) {
    return (
        <button className="secondary" type="button" onClick={open}>
            <Plus size={18} />
            {label}
        </button>
    );
}

export function Vehicles() {
    const list = useList<Vehicle>("/vehicles");
    const [create, setCreate] = useState(false);
    const [notice, setNotice] = useState("");
    return (
        <Panel
            title="Vehicles"
            tools={
                <>
                    {!create && <NewButton label="New vehicle" open={() => setCreate(true)} />}
                    <Reload resource={list} />
                </>
            }
        >
            {notice && (
                <p className="notice" role="status">
                    {notice}
                </p>
            )}
            {create && (
                <Action<Vehicle>
                    label="Add vehicle"
                    run={(f) => ({
                        path: "/vehicles",
                        body: {
                            providerId: required(f, "provider"),
                            registration: required(f, "registration"),
                            ratedGrossG: grams(text(f, "weight")),
                            ratedCrates: Number(required(f, "crates")),
                        },
                    })}
                    done={(vehicle) => {
                        setCreate(false);
                        setNotice(`Vehicle #${vehicle.vehicleId} added. Use this ID when you publish a trip.`);
                        void list.load();
                    }}
                >
                    <div className="form-grid">
                        <ProviderChoice />
                        <Field name="registration" label="Registration" maxLength={32} />
                        <Weight name="weight" label="Rated gross load" />
                        <Field name="crates" label="Rated crate positions" type="number" min={1} max={2147483647} />
                    </div>
                </Action>
            )}
            <List resource={list} empty="No vehicles yet. Add one before publishing a trip.">
                {(rows) => (
                    <Ledger
                        headers={["Vehicle ID", "Registration", "Rated load", "Crate positions"]}
                        rows={rows.map((v) => ({
                            id: v.vehicleId,
                            cells: ["#" + v.vehicleId, v.registration, kg(v.ratedGrossG) + " kg", v.ratedCrates],
                        }))}
                    />
                )}
            </List>
        </Panel>
    );
}

export function Profiles() {
    const list = useList<Profile>("/storage-profiles");
    const [create, setCreate] = useState(false);
    const [notice, setNotice] = useState("");
    return (
        <Panel
            title="Handling profiles"
            tools={
                <>
                    {!create && <NewButton label="New profile" open={() => setCreate(true)} />}
                    <Reload resource={list} />
                </>
            }
        >
            {notice && (
                <p className="notice" role="status">
                    {notice}
                </p>
            )}
            {create && (
                <Action<Profile>
                    label="Approve profile"
                    run={(f) => ({
                        path: "/storage-profiles",
                        body: {
                            providerId: required(f, "provider"),
                            cropId: required(f, "crop"),
                            profileCode: required(f, "code"),
                            factoryKind: required(f, "kind"),
                            expectedRevision: Number(required(f, "revision")),
                        },
                    })}
                    done={(profile) => {
                        setCreate(false);
                        setNotice(`Profile #${profile.profileId} approved. Use this ID when you publish a bay-day.`);
                        void list.load();
                    }}
                >
                    <div className="form-grid">
                        <ProviderChoice />
                        <CropSelect name="crop" />
                        <Field name="code" label="Profile code" maxLength={40} pattern="[A-Za-z0-9_\-]+" />
                        <label>
                            Handling method
                            <select name="kind" required>
                                <option value="VentilatedCrates">Ventilated crates</option>
                                <option value="CoveredDry">Covered dry</option>
                            </select>
                        </label>
                        <Field
                            name="revision"
                            label="Current revision (0 for a new code)"
                            type="number"
                            min={0}
                            max={2147483646}
                            defaultValue={0}
                        />
                    </div>
                </Action>
            )}
            <List resource={list} empty="No handling profiles yet. Approve one before publishing a bay-day.">
                {(rows) => (
                    <Ledger
                        headers={["Profile ID", "Code", "Crop", "Method", "Revision"]}
                        rows={rows.map((p) => ({
                            id: p.profileId,
                            cells: [
                                "#" + p.profileId,
                                p.profileCode,
                                "#" + p.cropId,
                                words(p.factoryKind),
                                p.revision,
                            ],
                        }))}
                    />
                )}
            </List>
        </Panel>
    );
}
