"use client";

import { useCallback, useEffect, useRef, useState, type ReactNode } from "react";
import { ArrowLeft, BookOpen, LogOut, Menu, Plus, UserRound, X } from "lucide-react";
import {
  getSession,
  previewRole,
  roles,
  signOut,
  type Session,
  type ParticipantRole,
} from "@/lib/api";
import AccountPanel from "@/features/account/AccountPanel";
import Participants from "@/features/admin/Participants";
import BuyerWorkspace from "@/features/buyer/BuyerWorkspace";
import CoordinatorPlanning from "@/features/planning/CoordinatorPlanning";
import { CoordinatorQuotes, OrdersList, PanelMessage, PlanList } from "./Records";
import { MemberHome, PublicHome, previewLink } from "./Home";
import { Market, Requests } from "../marketplace/Market";
import { Trips, Storage } from "../logistics/Operations";
import { Profiles, Vehicles } from "../logistics/Setup";
import { Driving } from "../logistics/Tracking";
import { Problem } from "../shared/Controls";

const pages = {
  market: ["Marketplace", "Browse available produce and compare payment terms."],
  lots: ["My produce", "Publish a harvest or change the amount still available."],
  requests: ["Requests", "Review quantities, delivery windows and overnight storage."],
  plans: ["Shipment plans", "Group buyer requests into shared trips."],
  quotes: ["Buyer quotes", "Check the price, delivery terms and buyer consent."],
  orders: ["Orders", "Follow handoffs, receiving and settlement."],
  trips: ["Transport", "Check trip capacity, fares and collection progress."],
  storage: ["Storage", "Review bay availability and booked arrivals."],
  driving: ["My trips", "Share your location with the assigned coordinator during a delivery."],
  participants: ["Participants", "Create coordinator accounts and manage participant access."],
};
type Page = keyof typeof pages;
const access: Record<ParticipantRole, Page[]> = {
  Farmer: ["lots", "market"],
  Buyer: ["market", "requests", "quotes", "orders"],
  Coordinator: ["requests", "plans", "quotes", "orders", "trips", "storage", "market"],
  TransportOperator: ["trips"],
  StorageOperator: ["storage"],
  Driver: ["driving"],
  Admin: ["participants"],
};
const guide = [
  ["List the harvest", "Farmers publish available produce, pickup times and payment terms."],
  ["Request produce", "Buyers choose a quantity, destination, delivery window and any storage."],
  [
    "Prepare a plan",
    "A coordinator claims requests, groups compatible loads and gets a fare from the carrier.",
  ],
  ["Collect buyer consent", "Each buyer reviews their sources, fees and advance before accepting a quote."],
  [
    "Confirm the shipment",
    "The coordinator reserves stock, transport and storage. Operators record each handoff.",
  ],
  [
    "Receive and settle",
    "Buyers record what arrived and what they accepted. The receipt shows the remaining balance.",
  ],
];
function navigate(page: string, detail?: string) {
  window.location.hash = page + (detail ? "/" + detail : "");
}
function pageInfo(slug: Page) {
  return { slug, title: pages[slug][0], description: pages[slug][1] };
}
function Brand({ footer = false }: { footer?: boolean }) {
  const clipId = footer ? "footer-field" : "field";
  return (
    <a href="#overview" className="brand" aria-label="FarmerFriendly home">
      <svg width="41" height="41" viewBox="0 0 44 44" fill="none" aria-hidden="true">
        <clipPath id={clipId}>
          <circle cx="22" cy="22" r="21" />
        </clipPath>
        <g clipPath={"url(#" + clipId + ")"} fill="currentColor">
          <circle cx="22" cy="22" r="20" fill="none" stroke="currentColor" strokeWidth="2.5" />
          <path d="M0 20Q29 20 44 42V46H0Z" />
          <path d="M44 17Q27 17 12 34L24 45H44Z" />
          <circle cx="23" cy="15" r="6.5" />
          <path
            d="M-2 19Q25 18 42 42M-2 25Q18 24 34 46M-2 31Q12 30 23 46M24 25Q35 18 45 18M30 29Q39 24 45 24M35 34Q40 31 45 30"
            stroke="var(--color-paper)"
            strokeWidth="2.2"
            fill="none"
          />
        </g>
      </svg>
      FarmerFriendly
    </a>
  );
}
function Modal({
  children,
  label,
  onClose,
  panelClass = "",
}: {
  children: ReactNode;
  label: string;
  onClose: () => void;
  panelClass?: string;
}) {
  const ref = useRef<HTMLDialogElement>(null);
  useEffect(() => {
    const d = ref.current;
    if (d && !d.open) d.showModal();
    return () => {
      if (d?.open) d.close();
    };
  }, []);
  return (
    <dialog
      ref={ref}
      className={"modal " + panelClass}
      aria-label={label}
      onCancel={(e) => {
        e.preventDefault();
        onClose();
      }}
      onClick={(e) => {
        if (e.target === ref.current) {
          const rect = ref.current!.getBoundingClientRect();
          if (
            e.clientX < rect.left ||
            e.clientX > rect.right ||
            e.clientY < rect.top ||
            e.clientY > rect.bottom
          )
            onClose();
        }
      }}
    >
      {children}
    </dialog>
  );
}

export default function Workspace() {
  const [hash, setHash] = useState("overview"),
    [menuOpen, setMenuOpen] = useState(false);
  const [session, setSession] = useState<Session | null>(null),
    [checking, setChecking] = useState(true),
    [sessionError, setSessionError] = useState("");
  const [modal, setModal] = useState<"account" | "join" | "guide" | null>(null),
    [notice, setNotice] = useState("");
  const [preview, setPreview] = useState<ParticipantRole | null>(null);
  const [pending, setPending] = useState<string | null>(null);
  const version = useRef(0);
  const refresh = useCallback(async () => {
    const n = ++version.current;
    const role = previewRole();
    setPreview(role);
    try {
      const next = await getSession();
      if (n === version.current) {
        setSession(next);
        setSessionError("");
      }
    } catch {
      if (n === version.current) {
        setSession(null);
        setSessionError("Could not connect to the cooperative. Check your connection and try again.");
      }
    } finally {
      if (n === version.current) setChecking(false);
    }
  }, []);
  useEffect(() => {
    const sync = () => {
      const route = location.hash.slice(1) || "overview";
      setHash(route);
      setMenuOpen(false);
      if (route.startsWith("workspaces"))
        requestAnimationFrame(() => document.getElementById("workspaces")?.scrollIntoView());
      else window.scrollTo({ top: 0 });
    };
    sync();
    void refresh();
    window.addEventListener("hashchange", sync);
    window.addEventListener("focus", refresh);
    return () => {
      window.removeEventListener("hashchange", sync);
      window.removeEventListener("focus", refresh);
    };
  }, [refresh]);
  useEffect(() => {
    if (!menuOpen) return;
    const key = (e: KeyboardEvent) => {
      if (e.key === "Escape") {
        setMenuOpen(false);
        document.querySelector<HTMLButtonElement>(".mobile-toggle")?.focus();
      }
    };
    const outside = (e: PointerEvent) => {
      if (e.target instanceof Element && !e.target.closest(".masthead")) setMenuOpen(false);
    };
    window.addEventListener("keydown", key);
    window.addEventListener("pointerdown", outside);
    return () => {
      window.removeEventListener("keydown", key);
      window.removeEventListener("pointerdown", outside);
    };
  }, [menuOpen]);
  const user = session?.authenticated ? session.user : undefined;
  const [page, raw] = hash.split("/");
  const detail = raw === "new" || /^[1-9]\d{0,18}$/.test(raw || "") ? raw : undefined;
  const slug = Object.hasOwn(pages, page) ? (page as Page) : null;
  const links = (user ? access[user.role] : ["market" as const]).map(pageInfo);
  const isHome = !slug;
  const canRead = slug && links.some((l) => l.slug === slug);
  const showAccount = () => {
    if (previewRole()) return;
    setPending(null);
    setModal("account");
  };
  const close = () => {
    setPending(null);
    setModal(null);
  };
  const showGuide = () => {
    setMenuOpen(false);
    setModal("guide");
  };
  async function signedIn() {
    await refresh();
    close();
    if (pending) navigate(pending);
  }
  async function logout() {
    try {
      await signOut();
      ++version.current;
      setSession(null);
      navigate("overview");
      await refresh();
    } catch {
      setNotice("Sign-out failed. Please try again.");
    }
  }
  useEffect(() => {
    if (!notice) return;
    const timer = setTimeout(() => setNotice(""), 8000);
    return () => clearTimeout(timer);
  }, [notice]);
  const nav = [
    { id: "overview", title: "Overview" },
    ...links.map(({ slug, title }) => ({ id: slug, title })),
    ...(!user ? [{ id: "workspaces", title: "Workspaces" }] : []),
  ];
  function content() {
    if (!slug)
      return user ? (
        <MemberHome
          role={user.role}
          name={user.displayName}
          date={new Intl.DateTimeFormat("en-GB", { timeZone: "Asia/Dhaka", dateStyle: "long" }).format(
            new Date(),
          )}
          links={links}
          onGuide={showGuide}
        />
      ) : (
        <PublicHome
          hash={hash}
          onGuide={showGuide}
          onSignIn={showAccount}
          onJoin={() => setModal("join")}
          onPrivate={(target) => {
            setPending(target);
            setModal("account");
          }}
        />
      );
    const plan = slug === "plans" && detail;
    const title = plan ? (detail === "new" ? "New plan" : "Plan #" + detail) : pages[slug][0];
    const role = user?.role;
    const coordinator = role === "Coordinator";
    function view() {
      if (slug === "market" || (slug === "lots" && user && canRead))
        return <Market own={slug === "lots"} user={user} signIn={showAccount} />;
      if (!user)
        return (
          <PanelMessage
            locked
            title={checking ? "Checking your session…" : "Sign in to open this workspace"}
            text={checking ? undefined : "Use your cooperative account to access private records."}
            action={checking ? undefined : "Sign in"}
            onAction={showAccount}
          />
        );
      if (!canRead)
        return (
          <PanelMessage
            title="This workspace is restricted"
            text={"Your current role is " + roles[user.role] + "."}
            action="Back to overview"
            onAction={() => navigate("overview")}
          />
        );
      if (slug === "requests") return <Requests coordinator={coordinator} />;
      if (slug === "trips")
        return (
          <>
            <Trips coordinator={coordinator} />
            {!coordinator && <Vehicles />}
          </>
        );
      if (slug === "storage")
        return (
          <>
            <Storage coordinator={coordinator} />
            {!coordinator && <Profiles />}
          </>
        );
      if (slug === "driving") return <Driving />;
      if (slug === "participants") return <Participants />;
      if (role === "Buyer")
        return (
          <BuyerWorkspace
            key={user.id}
            view={slug === "quotes" ? "quotes" : "orders"}
            requestId={detail}
            orderId={slug === "orders" && detail !== "new" ? detail : undefined}
          />
        );
      if (slug === "plans" && detail)
        return (
          <CoordinatorPlanning
            key={user.id + ":" + detail}
            planId={detail === "new" ? null : detail}
            onPlanChange={(id) => navigate("plans", id || undefined)}
            onNotify={setNotice}
          />
        );
      if (slug === "plans")
        return (
          <PlanList
            key={user.id}
            authenticated
            onOpen={(id) => navigate("plans", id)}
            onCreate={() => navigate("plans", "new")}
            onAll={() => navigate("plans")}
            onSignIn={showAccount}
          />
        );
      if (slug === "quotes") return <CoordinatorQuotes key={user.id} onPlan={(id) => navigate("plans", id)} />;
      return <OrdersList key={user.id} onPlan={(id) => navigate("plans", id)} />;
    }
    return (
      <div className="container work-page">
        {plan && (
          <button className="back-link" onClick={() => navigate("plans")}>
            <ArrowLeft size={18} />
            Shipment plans
          </button>
        )}
        <div className="page-head">
          <div>
            <h1>{title}</h1>
            {!plan && <p>{pages[slug][1]}</p>}
          </div>
          {coordinator && slug === "plans" && !detail && (
            <button className="primary" onClick={() => navigate("plans", "new")}>
              <Plus size={18} />
              Create a plan
            </button>
          )}
        </div>
        {sessionError && slug !== "market" && (
          <Problem message={sessionError} retry={() => void refresh()} />
        )}
        <div key={[user?.id, role, hash].join("-")} className="view">
          {view()}
        </div>
      </div>
    );
  }
  return (
    <div className="app-shell">
      <a
        href="#workspace-content"
        className="skip"
        onClick={(e) => {
          e.preventDefault();
          document.getElementById("workspace-content")?.focus();
        }}
      >
        Skip to content
      </a>
      {preview && (
        <div className="preview">
          <div className="container">
            <span>
              Read-only preview <span> / Sample records</span>
            </span>
            <select
              aria-label="Preview role"
              value={preview}
              onChange={(e) => {
                window.location.href = previewLink(e.target.value as ParticipantRole);
              }}
            >
              {Object.entries(roles).map(([k, v]) => (
                <option key={k} value={k}>
                  {v}
                </option>
              ))}
            </select>
            <a href="/">Exit preview</a>
          </div>
        </div>
      )}
      <header className="masthead">
        <div className="container bar">
          <Brand />
          <nav
            id="workspace-navigation"
            aria-label="Main navigation"
            className={"main-nav" + (menuOpen ? " opened" : "")}
          >
            {nav.map((item) => (
              <a
                key={item.id}
                href={"#" + item.id}
                aria-current={item.id === page ? "page" : undefined}
                onClick={() => setMenuOpen(false)}
              >
                {item.title}
              </a>
            ))}
            {!user && <button onClick={showGuide}>How it works</button>}
            {user && (
              <button className="mobile-guide" onClick={showGuide}>
                Workflow guide
              </button>
            )}
          </nav>
          <div className="account-area">
            {user ? (
              <>
                <button
                  className="help"
                  title="Workflow guide"
                  aria-label="Workflow guide"
                  onClick={showGuide}
                >
                  <BookOpen size={20} />
                </button>
                {!preview && (
                  <>
                    <span className="member-name">
                      <UserRound size={18} />
                      {user.displayName}
                    </span>
                    <button aria-label="Sign out" title="Sign out" onClick={() => void logout()}>
                      <LogOut size={19} />
                    </button>
                  </>
                )}
              </>
            ) : (
              <>
                <button className="sign-in" onClick={showAccount}>
                  Sign in
                </button>
                <button className="primary join" onClick={() => setModal("join")}>
                  Create account
                </button>
              </>
            )}
            <button
              type="button"
              className="mobile-toggle"
              aria-label={menuOpen ? "Close navigation" : "Open navigation"}
              aria-expanded={menuOpen}
              aria-controls="workspace-navigation"
              onClick={() => setMenuOpen((open) => !open)}
            >
              {menuOpen ? <X /> : <Menu />}
            </button>
          </div>
        </div>
      </header>
      <main id="workspace-content" tabIndex={-1}>
        {notice && (
          <div className="container">
            <div className="notice" role="status">
              {notice}
              <button aria-label="Dismiss notification" onClick={() => setNotice("")}>
                <X size={18} />
              </button>
            </div>
          </div>
        )}
        {content()}
      </main>
      <footer>
        <div className="container">
          <Brand footer />
          <span>Bangladesh</span>
          {isHome && sessionError && (
            <button className="link" onClick={() => void refresh()}>
              Reconnect to service
            </button>
          )}
          <button onClick={showGuide}>Workflow guide</button>
        </div>
      </footer>
      {modal && modal !== "guide" && !preview && (
        <Modal label="Account access" onClose={close}>
          <AccountPanel
            onAuthenticated={() => void signedIn()}
            onClose={close}
            initialRegister={modal !== "account"}
            offline={sessionError}
            retry={() => void refresh()}
          />
        </Modal>
      )}
      {modal === "guide" && (
        <Modal label="Shipment workflow guide" onClose={close} panelClass="guide-dialog">
          <div className="panel-head">
            <h2>Shipment workflow</h2>
            <button className="row-go" aria-label="Close guide" onClick={close}>
              <X size={19} />
            </button>
          </div>
          <ol>
            {guide.map(([name, desc], i) => (
              <li key={name}>
                <span>{i + 1}</span>
                <div>
                  <h3>{name}</h3>
                  <p>{desc}</p>
                </div>
              </li>
            ))}
          </ol>
          <button className="primary" onClick={close}>
            Got it
          </button>
        </Modal>
      )}
    </div>
  );
}
