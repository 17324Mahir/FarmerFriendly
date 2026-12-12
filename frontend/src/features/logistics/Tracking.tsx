import { useEffect, useRef, useState } from "react";
import { apiRequest, ApiError, newKey, previewRole } from "@/lib/api";
import { base, at, dateTime, errorText, useList } from "../shared/data";
import { Panel, Problem, List, Reload } from "../shared/Controls";
import { Status } from "../workspace/Records";
import map from "./bangladesh.json";

type Assignment = {
  tripId: string;
  destination: string;
  status: string;
  deliverFromUtc: string;
  sessionId?: string | null;
};
function Share({ trip }: { trip: Assignment }) {
  const [id, setId] = useState(trip.sessionId ?? "");
  const [sharing, setSharing] = useState(false),
    [busy, setBusy] = useState(false);
  const [error, setError] = useState(""),
    [message, setMessage] = useState("");
  const start = useRef(""),
    end = useRef("");
  const alive = useRef(false),
    active = useRef(false);
  useEffect(() => {
    alive.current = true;
    return () => {
      alive.current = false;
      active.current = false;
    };
  }, []);
  async function toggle(stop: boolean) {
    if (previewRole()) {
      setError("Location sharing is disabled in the sample shipment.");
      return;
    }
    if (busy) return;
    if (!stop && (!window.isSecureContext || !navigator.geolocation)) {
      setError("Open this page over HTTPS on a device with location services.");
      return;
    }
    setBusy(true);
    setError("");
    setMessage("");
    try {
      if (stop) {
        active.current = false;
        setSharing(false);
        end.current ||= newKey();
        await apiRequest(base + "/tracking-sessions/" + id + "/end", {
          method: "POST",
          body: {},
          key: end.current,
        });
        setId("");
        end.current = "";
        start.current = "";
        setMessage("Sharing ended.");
      } else {
        if (!id) {
          start.current ||= newKey();
          const res = await apiRequest<{ sessionId: string }>(
            base + "/trips/" + trip.tripId + "/tracking-sessions",
            { method: "POST", key: start.current, body: {} },
          );
          if (!alive.current) return;
          setId(res.data.sessionId);
        }
        active.current = true;
        setSharing(true);
      }
    } catch (e) {
      setError(errorText(e));
    } finally {
      setBusy(false);
    }
  }
  useEffect(() => {
    if (!id || !sharing || trip.status !== "Dispatched") return;
    let watch: number | undefined,
      sending = false;
    const abort = new AbortController();
    function clear() {
      if (watch != null) navigator.geolocation.clearWatch(watch);
      watch = undefined;
    }
    const sync = () => {
      clear();
      if (document.hidden) {
        setMessage("Updates paused while this page is hidden.");
        return;
      }
      setMessage("Waiting for a location fix…");
      watch = navigator.geolocation.watchPosition(
        async (pos) => {
          if (!active.current || document.hidden || sending || abort.signal.aborted) return;
          const { latitude, longitude, accuracy } = pos.coords;
          sending = true;
          try {
            const sampleId = newKey();
            await apiRequest(base + "/tracking-sessions/" + id + "/fixes", {
              method: "POST",
              key: sampleId,
              signal: abort.signal,
              body: {
                sampleId,
                capturedAtUtc: new Date(pos.timestamp).toISOString(),
                latitude,
                longitude,
                accuracyM: accuracy,
              },
            });
            if (!abort.signal.aborted) {
              setError("");
              setMessage(
                "Last location shared at " + dateTime(new Date(pos.timestamp).toISOString()) + " (Dhaka).",
              );
            }
          } catch (e) {
            if (abort.signal.aborted) return;
            if (e instanceof ApiError && [401, 403, 404, 409].includes(e.status)) {
              clear();
              active.current = false;
              setSharing(false);
            }
            setError(errorText(e));
          } finally {
            sending = false;
          }
        },
        (err) => {
          if (abort.signal.aborted) return;
          if (err.code === 1) {
            clear();
            active.current = false;
            setSharing(false);
          }
          setMessage("");
          setError("Location unavailable. Check device permissions and signal.");
        },
        { enableHighAccuracy: true, maximumAge: 0, timeout: 15000 },
      );
    };
    sync();
    document.addEventListener("visibilitychange", sync);
    return () => {
      abort.abort();
      clear();
      document.removeEventListener("visibilitychange", sync);
    };
  }, [id, sharing, trip.status]);
  return (
    <div className="stack">
      <p>
        Only your assigned coordinator can see your position. Keep this page open for updates. End sharing
        to close the session.
      </p>
      <div className="actions">
        {!sharing && (
          <button className="primary" disabled={busy || !!previewRole()} onClick={() => void toggle(false)}>
            {id ? "Resume location sharing" : "Share my location"}
          </button>
        )}
        {id && (
          <button className="secondary" disabled={busy} onClick={() => void toggle(true)}>
            End sharing
          </button>
        )}
      </div>
      {previewRole() && <small>Location is disabled in preview.</small>}
      {message && <p role="status">{message}</p>}
      {error && <Problem message={error} />}
    </div>
  );
}
export function Driving() {
  const list = useList<Assignment>("/driver/trips");
  return (
    <Panel title="Assigned deliveries" tools={<Reload resource={list} />}>
      <List resource={list} empty="Your assigned trips will appear here.">
        {(trips) =>
          trips.map((t) => (
            <article className="lined stack" key={t.tripId}>
              <div className="panel-head">
                <h3>
                  Trip #{t.tripId} to {t.destination}
                </h3>
                <Status state={t.status} />
              </div>
              <p>Delivery from {dateTime(t.deliverFromUtc)} (Dhaka)</p>
              {t.status === "Dispatched" ? (
                <Share trip={t} />
              ) : (
                <p className="muted">Location sharing is available during dispatch only.</p>
              )}
            </article>
          ))
        }
      </List>
    </Panel>
  );
}
type Fix = {
  available: boolean;
  capturedAtUtc: string;
  latitude: number;
  longitude: number;
  accuracyM: number;
};
export function Position({ tripId }: { tripId: string }) {
  const preview = !!previewRole();
  const [fix, setFix] = useState<Fix | null>(null),
    [error, setError] = useState("");
  const [now, setNow] = useState(0);
  useEffect(() => {
    const controller = new AbortController();
    let timeout: number | undefined;
    async function read() {
      let poll = !preview;
      try {
        const { data } = await apiRequest<Fix>(base + "/trips/" + tripId + "/latest-position", {
          signal: controller.signal,
        });
        if (!controller.signal.aborted) {
          setFix(data.available ? data : null);
          setError("");
        }
      } catch (e) {
        if (controller.signal.aborted) return;
        if (e instanceof ApiError && [401, 403, 404, 409].includes(e.status)) {
          setFix(null);
          poll = false;
        }
        setError(errorText(e));
      } finally {
        if (!controller.signal.aborted && poll) timeout = window.setTimeout(read, 2000);
      }
    }
    setNow(Date.now());
    void read();
    const timer = preview ? undefined : window.setInterval(() => setNow(Date.now()), 1000);
    return () => {
      controller.abort();
      clearTimeout(timeout);
      clearInterval(timer);
    };
  }, [tripId, preview]);
  const age = fix ? Math.max(0, Math.floor((now - at(fix.capturedAtUtc).getTime()) / 1000)) : 0;
  // Equirectangular coordinates match our local Natural Earth outline. No third-party tile requests.
  const x = fix ? (+fix.longitude - 87.7) * 55 : 0,
    y = fix ? (27 - Number(fix.latitude)) * 60 : 0;
  return (
    <div className="position">
      <svg viewBox="0 0 300 390" role="img" aria-label="Trip location in Bangladesh">
        <path d={map.outline} fill="var(--color-paper-3)" stroke="var(--color-rule-2)" />
        {map.cities.map((city) => (
          <text key={city.name} x={city.xy[0]} y={city.xy[1]} textAnchor="middle" fill="currentColor">
            {city.name}
          </text>
        ))}
        {fix && (
          <circle cx={x} cy={y} r="6" fill="var(--color-accent)" stroke="var(--surface)" strokeWidth={2} />
        )}
      </svg>
      <div className="stack">
        {error && <Problem message={error} />}
        {!fix ? (
          <p>Location unavailable</p>
        ) : (
          <>
            <h3>{preview ? "Sample position" : age >= 60 ? "Stale location" : "Last position"}</h3>
            {preview ? (
              <p>This example uses a fixed point on the map.</p>
            ) : (
              <p>{age} seconds ago, within {fix.accuracyM} m</p>
            )}
            <p>Captured {dateTime(fix.capturedAtUtc)} (Dhaka)</p>
            <p>
              {fix.latitude}, {fix.longitude}
            </p>
          </>
        )}
        <small>Map data from Natural Earth</small>
      </div>
    </div>
  );
}
