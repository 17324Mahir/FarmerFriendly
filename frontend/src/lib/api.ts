export type ParticipantRole = "Coordinator" | "Buyer" | "Farmer" | "TransportOperator" | "StorageOperator" | "Driver";

export type Session = {
  authenticated: boolean;
  csrfToken: string;
  user?: { id: number; displayName: string; role: ParticipantRole };
};

type RequestOptions = { method?: string; body?: unknown; etag?: string; key?: string };
type ApiResponse<T> = { data: T; etag: string | null };
type ProblemDetails = { title?: string; code?: string; errors?: Record<string, string[]> };

export class ApiError extends Error {
  constructor(
    public readonly status: number,
    public readonly code: string,
    message: string,
    public readonly errors?: Record<string, string[]>,
  ) {
    super(message);
    this.name = "ApiError";
  }
}

async function request<T>(path: string, init: RequestInit): Promise<ApiResponse<T>> {
  if (!path.startsWith("/api/v1/")) throw new Error("Use a HarvestBridge API path.");
  let response: Response;
  try {
    response = await fetch(path, { ...init, cache: "no-store", credentials: "same-origin", mode: "same-origin" });
  } catch {
    throw new ApiError(0, "network_unavailable", "Could not reach HarvestBridge. Check your connection and try again.");
  }
  const isJson = response.headers.get("content-type")?.includes("json");
  if (!response.ok) {
    const problem: ProblemDetails = isJson ? await response.json().catch(() => ({})) : {};
    const fieldMessage = problem.errors && Object.values(problem.errors).flat().join(" ");
    if (problem.code === "invalid_csrf_token" || response.status === 401) resetBootstrap();
    throw new ApiError(response.status, problem.code || "request_failed",
      fieldMessage || problem.title || "The API could not complete this request. Please try again.", problem.errors);
  }
  if (response.status !== 204 && !isJson)
    throw new ApiError(response.status, "unexpected_response", "HarvestBridge returned an unexpected response.");
  return {
    data: response.status === 204 ? undefined as T : await response.json() as T,
    etag: response.headers.get("etag"),
  };
}

let csrf: string | undefined;
let bootstrap: Promise<Session> | undefined;
let generation = 0;

function resetBootstrap() {
  generation += 1;
  csrf = undefined;
  bootstrap = undefined;
}

export function getSession(): Promise<Session> {
  if (!bootstrap) {
    const current = generation;
    bootstrap = request<Session>("/api/v1/auth/session", { headers: { Accept: "application/json" } })
      .then(({ data }) => {
        if (current === generation) csrf = data.csrfToken;
        return data;
      }).finally(() => { if (current === generation) bootstrap = undefined; });
  }
  return bootstrap;
}

export async function apiRequest<T>(path: string, options: RequestOptions = {}): Promise<ApiResponse<T>> {
  const method = (options.method || "GET").toUpperCase();
  const headers = new Headers({ Accept: "application/json" });
  const mutating = !["GET", "HEAD", "OPTIONS"].includes(method);
  if (mutating) headers.set("X-CSRF-TOKEN", csrf || (await getSession()).csrfToken);
  if (options.body !== undefined) headers.set("Content-Type", "application/json");
  if (options.etag) headers.set("If-Match", options.etag);
  if (options.key) headers.set("Idempotency-Key", options.key);
  const result = await request<T>(path, {
    method, headers, body: options.body === undefined ? undefined : JSON.stringify(options.body),
  });
  if (mutating && (path === "/api/v1/auth/login" || path === "/api/v1/auth/logout")) {
    resetBootstrap();
    await getSession();
  }
  return result;
}

export function newKey(): string {
  return crypto.randomUUID();
}

export async function signOut(): Promise<void> {
  await apiRequest("/api/v1/auth/logout", { method: "POST" });
}
