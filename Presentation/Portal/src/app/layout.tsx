import type { Metadata } from "next";
import type { ReactNode } from "react";
import "@fontsource-variable/hanken-grotesk/wght.css";
import "@fontsource-variable/vollkorn/wght.css";
import "./globals.css";

export const metadata: Metadata = {
  title: "FarmerFriendly | Agricultural cooperative",
  description: "Buy produce from local farms, plan shared deliveries and track orders in Bangladesh.",
};

export default function RootLayout({ children }: { children: ReactNode }) {
  return (
    <html lang="en">
      <body>{children}</body>
    </html>
  );
}
