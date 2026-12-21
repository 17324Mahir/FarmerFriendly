"use client";

import { useState, type FormEvent } from "react";
import { apiRequest } from "../../lib/api";
import styles from "./account.module.css";
import { Problem } from "../shared/Controls";

type Props = {
  onAuthenticated: () => void;
  onClose: () => void;
  initialRegister?: boolean;
  offline?: string;
  retry: () => void;
};

export default function AccountPanel({
  onAuthenticated,
  onClose,
  initialRegister = false,
  offline,
  retry,
}: Props) {
  const [register, setRegister] = useState(initialRegister);
  const [email, setEmail] = useState("");
  const [password, setPassword] = useState("");
  const [displayName, setDisplayName] = useState("");
  const [role, setRole] = useState("Buyer");
  const [reveal, setReveal] = useState(false);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState("");
  const [notice, setNotice] = useState("");

  function switchMode() {
    setRegister(!register);
    setError("");
    setNotice("");
    setPassword("");
    setReveal(false);
  }

  async function submit(event: FormEvent) {
    event.preventDefault();
    if (busy) return;
    setBusy(true);
    setError("");
    setNotice("");
    try {
      if (register) {
        await apiRequest("/api/v1/auth/register", {
          method: "POST",
          body: { displayName: displayName.trim(), email: email.trim(), password, role },
        });
        setRegister(false);
        setPassword("");
        setReveal(false);
        setNotice("Account created. Sign in with your new password.");
      } else {
        await apiRequest("/api/v1/auth/login", { method: "POST", body: { email: email.trim(), password } });
        onAuthenticated();
      }
    } catch (cause) {
      setError(cause instanceof Error ? cause.message : "Your request could not be completed.");
    } finally {
      setBusy(false);
    }
  }

  return (
    <section className={styles.panel} aria-labelledby="account-title">
      <button className={styles.close} type="button" onClick={onClose} aria-label="Close account dialog">
        ×
      </button>
      <h2 id="account-title">{register ? "Create your account" : "Sign in to FarmerFriendly"}</h2>
      <p className={styles.intro}>
        {register
          ? "Register as a buyer or farmer in the cooperative."
          : "Use your cooperative account to open your workspace."}
      </p>
      <form onSubmit={submit} className={styles.form}>
        {offline && !error && <Problem message={offline} retry={retry} />}
        {register && (
          <>
            <label>
              Display name
              <input
                name="displayName"
                autoComplete="name"
                maxLength={120}
                required
                value={displayName}
                onChange={e => setDisplayName(e.target.value)}
              />
            </label>
            <label>
              Account role
              <select name="role" value={role} onChange={e => setRole(e.target.value)}>
                <option value="Buyer">Buyer</option>
                <option value="Farmer">Farmer</option>
              </select>
            </label>
          </>
        )}
        <label>
          Email address
          <input
            name="email"
            type="email"
            autoComplete="email"
            maxLength={256}
            required
            placeholder="you@example.com"
            value={email}
            onChange={e => setEmail(e.target.value)}
          />
        </label>
        <label>
          Password
          <span className={styles.password}>
            <input
              name="password"
              type={reveal ? "text" : "password"}
              autoComplete={register ? "new-password" : "current-password"}
              required
              minLength={register ? 6 : undefined}
              maxLength={256}
              value={password}
              onChange={e => setPassword(e.target.value)}
              aria-describedby={register ? "password-hint" : undefined}
            />
            <button
              type="button"
              aria-label={reveal ? "Hide password" : "Show password"}
              onClick={() => setReveal(!reveal)}
            >
              {reveal ? "Hide" : "Show"}
            </button>
          </span>
        </label>
        {register && (
          <p id="password-hint" className={styles.hint}>
            Use at least six characters, with uppercase, lowercase, a number and a symbol.
          </p>
        )}
        {error && (
          <p role="alert" className={styles.error}>
            {error}
          </p>
        )}
        {notice && (
          <p role="status" className={styles.notice}>
            {notice}
          </p>
        )}
        <button className={styles.primary} type="submit" disabled={busy}>
          {busy ? "Please wait…" : register ? "Create account" : "Sign in"}
        </button>
      </form>
      <div className={styles.footer}>
        {register ? "Already registered?" : "New buyer or farmer?"}{" "}
        <button type="button" onClick={switchMode} disabled={busy}>
          {register ? "Sign in" : "Create an account"}
        </button>
      </div>
    </section>
  );
}
