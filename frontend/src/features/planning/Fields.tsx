import type { InputHTMLAttributes, ReactNode } from "react";
import s from "./planning.module.css";

type InputProps = InputHTMLAttributes<HTMLInputElement> & { label: string };
export function Field({ label, ...props }: InputProps) {
  return <label className={s.field}><span>{label}</span><input {...props} /></label>;
}

export function IdField(props: InputProps) {
  return <Field required inputMode="numeric" pattern="[0-9]+" maxLength={19} autoComplete="off" {...props} />;
}

export function Section({ title, children }: { title: string; children: ReactNode }) {
  return <section className={s.card}><h2>{title}</h2>{children}</section>;
}

export function Notice({ children }: { children: ReactNode }) {
  return <div className={s.notice} role="alert">{children}</div>;
}
