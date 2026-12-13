import { execFileSync } from "node:child_process";
import { mkdtempSync, readFileSync, rmSync } from "node:fs";
import { tmpdir } from "node:os";
import { join } from "node:path";
import tls from "node:tls";

const api = new URL(process.env.HARVESTBRIDGE_API_ORIGIN || "https://localhost:7062");
if (api.protocol !== "https:" || api.username || api.password || api.pathname !== "/" || api.search || api.hash)
  throw new Error("HARVESTBRIDGE_API_ORIGIN must be an HTTPS origin.");

// Keep the ASP.NET development certificate local to this Node process. Export
// its public certificate only. No keychain trust or TLS bypass is required.
function trustLocalDevelopmentApi() {
  if (typeof tls.setDefaultCACertificates !== "function") return;
  const directory = mkdtempSync(join(tmpdir(), "harvestbridge-ca-"));
  try {
    const pem = join(directory, "localhost.pem");
    execFileSync("dotnet", ["dev-certs", "https", "--export-path", pem, "--format", "PEM"], { stdio: "pipe" });
    tls.setDefaultCACertificates([...tls.getCACertificates("default"), readFileSync(pem, "utf8")]);
  } finally {
    rmSync(directory, { recursive: true, force: true });
  }
}

/** @type {import("next").NextConfig} */
export default function config(phase) {
  if (phase === "phase-development-server" && api.origin === "https://localhost:7062")
    trustLocalDevelopmentApi();
  return {
    devIndicators: false,
    async rewrites() {
      return [{ source: "/api/v1/:path*", destination: `${api.origin}/api/v1/:path*` }];
    },
  };
}
