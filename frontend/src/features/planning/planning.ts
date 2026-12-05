import { useRef, useState } from "react";
import { apiRequest, ApiError, newKey } from "@/lib/api";

export type Plan = {
  planId: string;
  tripId: string;
  state: string;
  round: number;
  requests: { requestId: string; quoteVersionId: string | null; accepted: boolean }[];
};

export type Quote = {
  quoteVersionId: string;
  planId: string;
  requestId: string;
  buyerId: number;
  round: number;
  accepted: boolean;
  issuedAtUtc: string;
  destination: string;
  fareOfferId: string;
  lines: {
    quoteLineId: string; lotId: string; farmLabel: string; netG: string; grossG: string; crates: number;
    pricePerKgBdt: string; termCode: string; produceAdvancePct: string | null;
    produceValueBdt: string; freightShareBdt: string; storageFeeBdt: string; advanceDueBdt: string;
    storageDays: { bayDayId: string; date: string; feeBdt: string }[];
  }[];
  produceValueBdt: string;
  freightShareBdt: string;
  storageFeeBdt: string;
  totalBdt: string;
  dueNowBdt: string;
  expectedDeliveryBalanceBdt: string;
};

export const apiBase = "/api/v1";
export const pageState = (state: string) => state === "CancelPending" ? "Cancellation pending" : state;

export function positiveId(input: string, label: string) {
  const value = input.trim().replace(/^0+(?=\d)/, "");
  if (!/^[1-9]\d{0,18}$/.test(value) || (value.length === 19 && value > "9223372036854775807"))
    throw new Error(`Enter a positive whole number for ${label}.`);
  return value;
}

export function idList(input: string) {
  const ids = input.trim().split(/[\s,]+/).map(value => positiveId(value, "each request ID"));
  if (new Set(ids).size !== ids.length) throw new Error("Each request ID must appear once.");
  return ids;
}

export function amount(value: string) {
  return value.replace(/\B(?=(\d{3})+\.)/g, ",");
}

export function message(error: unknown) {
  if (error instanceof ApiError) {
    if (error.code === "module_unavailable") return "A required teammate module is unavailable. You can retry when it is connected.";
    if (error.status === 412) return "This version has changed. Refresh the plan or request, then review your changes before submitting.";
    if (error.status === 401) return "Your session has expired. Sign in again.";
  }
  return error instanceof Error ? error.message : "The request could not be completed. Try again.";
}

export function usePlanCommand() {
  const keys = useRef(new Map<string, string>());
  const active = useRef(false);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState("");

  async function run<T>(path: string, body: unknown, etag?: string, method = "POST") {
    // A refreshed ETag can follow a lost success response. Keep the original submission key.
    const fingerprint = JSON.stringify([method, path, body]);
    const key = keys.current.get(fingerprint) ?? newKey();
    keys.current.set(fingerprint, key);
    const result = await apiRequest<T>(path, { method, body, etag, key });
    keys.current.delete(fingerprint);
    return result.data;
  }

  async function submit(action: () => Promise<void>) {
    if (active.current) return;
    active.current = true;
    setBusy(true);
    setError("");
    try { await action(); }
    catch (failure) { setError(message(failure)); }
    finally { active.current = false; setBusy(false); }
  }
  return { run, submit, busy, error, clearError: () => setError("") };
}
export type PlanCommand = ReturnType<typeof usePlanCommand>;
