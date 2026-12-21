import { useCallback, useEffect, useRef, useState } from "react";
import { apiRequest, ApiError } from "@/lib/api";

export type Page<T> = { items: T[]; nextCursor?: string | null };
export const base = "/api/v1";
export const at = (value: string) => new Date(/Z$|[+-]\d\d:\d\d$/i.test(value) ? value : value + "Z");
const fmt = new Intl.DateTimeFormat("en-GB", {
  timeZone: "Asia/Dhaka",
  dateStyle: "medium",
  timeStyle: "short",
});
export function dateTime(value?: string) {
  return value && Number.isFinite(at(value).getTime()) ? fmt.format(at(value)) : "Unavailable";
}
export function local(value?: string) {
  if (!value) return "";
  return new Date(at(value).getTime() + 6 * 3600000).toISOString().slice(0, 16);
}
export function utc(value: string) {
  if (!value) throw new Error("Choose a date and time.");
  return new Date(value + "+06:00").toISOString();
}
export function range(start: string, end: string) {
  if (!start || !end || start >= end) throw new Error("Choose an end after the start.");
}
export function errorText(error: unknown) {
  if (error instanceof ApiError) {
    if (error.status === 412) return "This record has changed. Refresh before editing again.";
    if (error.status === 401) return "Your session expired. Sign in again.";
    if (error.code === "module_unavailable")
      return "This service is not connected yet. Try again when it is available.";
  }
  return error instanceof Error ? error.message : "Could not complete this request. Try again.";
}
export function useRead<T>(path: string | null, merge?: (prior: T, next: T) => T) {
  const [data, setData] = useState<T | null>(null);
  const [loading, setLoading] = useState(!!path);
  const [error, setError] = useState("");
  const [last, setLast] = useState("");
  const [etag, setEtag] = useState<string | null>(null);
  const request = useRef<AbortController | null>(null);
  const [active, setActive] = useState(path);
  const load = useCallback(
    async (cursor?: string) => {
      if (!path) return;
      request.current?.abort();
      const controller = new AbortController();
      request.current = controller;
      setLoading(true);
      setError("");
      try {
        const ext = cursor ? (path.includes("?") ? "&" : "?") + "cursor=" + encodeURIComponent(cursor) : "";
        const result = await apiRequest<T>(base + path + ext, { signal: controller.signal });
        if (!controller.signal.aborted) {
          setData((old) => (cursor && merge && old ? merge(old, result.data) : result.data));
          setEtag(result.etag);
          setLast(dateTime(new Date().toISOString()));
        }
      } catch (err) {
        if (controller.signal.aborted) return;
        if (err instanceof ApiError && [401, 403, 404].includes(err.status)) {
          setData(null);
          setLast("");
        }
        setError(errorText(err));
      } finally {
        if (!controller.signal.aborted) setLoading(false);
      }
    },
    [path, merge],
  );
  useEffect(() => {
    setActive(path);
    setData(null);
    setEtag(null);
    setLast("");
    setError("");
    setLoading(!!path);
    void load();
    return () => request.current?.abort();
  }, [path, load]);
  return {
    etag: active === path ? etag : null,
    data: active === path ? data : null,
    loading: active !== path || loading,
    error: active === path ? error : "",
    last,
    load,
  };
}
function append<T>(old: Page<T>, next: Page<T>): Page<T> {
  return { ...next, items: [...old.items, ...next.items] };
}
export function useList<T>(path: string | null) {
  return useRead<Page<T>>(path, append<T>);
}
export function useAllPages<T>(path: string | null) {
  const resource = useList<T>(path);
  const cursor = resource.data?.nextCursor;
  useEffect(() => {
    if (cursor && !resource.loading && !resource.error) void resource.load(cursor);
  }, [cursor, resource.loading, resource.error, resource.load]);
  return {
    ...resource,
    loading: resource.loading || (!!cursor && !resource.error),
  };
}
export const text = (f: FormData, key: string) => String(f.get(key) ?? "").trim();
export function required(f: FormData, key: string) {
  const value = text(f, key);
  if (!value) throw new Error("Fill in all required fields.");
  return value;
}
export function version(value?: string | null) {
  if (!value) throw new Error("This record has no version. Refresh before saving.");
  return value;
}
export function kg(value: string) {
  const raw = String(value).padStart(4, "0"),
    decimal = raw.slice(-3).replace(/0+$/, "");
  return raw.slice(0, -3) + (decimal ? "." + decimal : "");
}
export function grams(value: string, allowZero = false) {
  if (!/^\d{1,16}(\.\d{1,3})?$/.test(value))
    throw new Error("Use kilograms with up to three decimal places.");
  const [whole, decimal = ""] = value.split(".");
  const g = BigInt(whole + decimal.padEnd(3, "0"));
  if ((g === BigInt(0) && !allowZero) || g > BigInt("9223372036854775807"))
    throw new Error("Enter a valid weight in kilograms.");
  return String(g);
}
export function decimal(value: string) {
  const m = /^(\d{1,17})(?:\.(\d{1,2}))?$/.exec(value);
  if (!m) throw new Error("Enter a nonnegative amount with up to two decimal places.");
  return BigInt(m[1]) + "." + (m[2] ?? "").padEnd(2, "0");
}
export function money(value: string) {
  const [whole, frac] = String(value).split(".");
  return "৳" + whole.replace(/\B(?=(\d{3})+(?!\d))/g, ",") + (frac && frac !== "00" ? "." + frac : "");
}
export function words(value: string) {
  return value.replace(/([a-z])([A-Z])/g, "$1 $2");
}
export function params(values: Record<string, string>) {
  const query = new URLSearchParams(Object.entries(values).filter(([, v]) => !!v)).toString();
  return query ? "?" + query : "";
}
