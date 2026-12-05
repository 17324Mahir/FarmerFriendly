import type { Metadata } from "next";
import type { ReactNode } from "react";
import "@fontsource-variable/dm-sans/wght.css";
import "@fontsource/dm-serif-text/latin-400.css";
import "@fontsource/dm-serif-text/latin-400-italic.css";
import "./globals.css";

export const metadata: Metadata = {
  title: "HarvestBridge · Cooperative workspace",
  description:
    "Plan shared produce shipments, review buyer quotes and track cooperative orders.",
};

export default function RootLayout({ children }: { children: ReactNode }) {
  return (
    <html lang="en">
      <body>{children}</body>
    </html>
  );
}
