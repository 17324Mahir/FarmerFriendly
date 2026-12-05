"use client";

import {
  useCallback,
  useEffect,
  useRef,
  useState,
  type ReactNode,
} from "react";
import {
  ArrowLeft,
  ArrowRight,
  ArrowUpRight,
  BookOpen,
  CalendarDays,
  Check,
  CircleHelp,
  ClipboardList,
  FileText,
  LayoutDashboard,
  LogIn,
  LogOut,
  Menu,
  Plus,
  Route,
  Truck,
  UserRound,
  Wheat,
  X,
} from "lucide-react";
import { getSession, signOut, type Session } from "@/lib/api";
import AccountPanel from "@/features/account/AccountPanel";
import BuyerWorkspace from "@/features/buyer/BuyerWorkspace";
import CoordinatorPlanning from "@/features/planning/CoordinatorPlanning";
import {
  CoordinatorQuotes,
  OrdersList,
  PanelMessage,
  PlanList,
} from "./Records";

const menu = [
  { id: "overview", title: "Overview", icon: LayoutDashboard },
  { id: "plans", title: "Shipment plans", icon: Route },
  { id: "quotes", title: "Buyer quotes", icon: FileText },
  { id: "orders", title: "Orders", icon: Truck },
] as const;
const tools = [
  {
    id: "plans",
    title: "Shipment plans",
    copy: "Group buyer requests into a shared trip.",
    icon: Route,
    photo: "shipment-harvest",
  },
  {
    id: "quotes",
    title: "Buyer quotes",
    copy: "Review pricing and buyer acceptance.",
    icon: FileText,
    photo: "buyer-ledger",
  },
  {
    id: "orders",
    title: "Order tracking",
    copy: "Follow confirmed orders and handoffs.",
    icon: Truck,
    photo: "order-truck",
  },
] as const;
const guide = [
  ["Prepare a plan", "Claim compatible buyer requests and assign their trip."],
  [
    "Collect buyer consent",
    "Issue a quote round. Each buyer accepts their own version.",
  ],
  [
    "Confirm the shipment",
    "Reserve stock, transport and storage together, then track the orders.",
  ],
] as const;
type RouteName = (typeof menu)[number]["id"];
type RouteState = { page: RouteName; detail?: string };
const home: RouteState = { page: "overview" };

function readRoute(): RouteState {
  const [page, detail] = window.location.hash.slice(1).split("/");
  if (!menu.some((n) => n.id === page)) return home;
  return {
    page: page as RouteName,
    detail:
      page === "plans" && (detail === "new" || /^[1-9]\d*$/.test(detail || ""))
        ? detail
        : undefined,
  };
}
function go(page: RouteName, detail?: string) {
  window.location.hash = page + (detail ? "/" + detail : "");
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
  const [route, setRoute] = useState<RouteState>(home),
    [menuOpen, setMenuOpen] = useState(false);
  const [session, setSession] = useState<Session | null>(null),
    [sessionError, setSessionError] = useState(""),
    [checking, setChecking] = useState(true);
  const [modal, setModal] = useState<"account" | "guide" | null>(null),
    [notice, setNotice] = useState("");
  const [date, setDate] = useState("");
  const sessionVersion = useRef(0);
  const user = session?.authenticated ? session.user : undefined;
  const refresh = useCallback(async () => {
    const current = ++sessionVersion.current;
    try {
      const next = await getSession();
      if (current === sessionVersion.current) {
        setSession(next);
        setSessionError("");
      }
    } catch {
      if (current === sessionVersion.current) {
        setSession(null);
        setSessionError(
          "The API could not be reached. Check the connection and try again.",
        );
      }
    } finally {
      if (current === sessionVersion.current) setChecking(false);
    }
  }, []);
  useEffect(() => {
    const sync = () => {
      setRoute(readRoute());
      setMenuOpen(false);
      window.scrollTo({ top: 0 });
    };
    sync();
    setDate(
      new Intl.DateTimeFormat("en-GB", {
        timeZone: "Asia/Dhaka",
        day: "numeric",
        month: "long",
        year: "numeric",
        weekday: "long",
      }).format(new Date()),
    );
    const active = () => {
      void refresh();
    };
    active();
    window.addEventListener("hashchange", sync);
    window.addEventListener("focus", active);
    return () => {
      window.removeEventListener("hashchange", sync);
      window.removeEventListener("focus", active);
    };
  }, [refresh]);
  useEffect(() => {
    if (!notice) return;
    const timer = setTimeout(() => setNotice(""), 6000);
    return () => clearTimeout(timer);
  }, [notice]);
  useEffect(() => {
    if (!menuOpen) return;
    function dismiss(event: KeyboardEvent) {
      if (event.key === "Escape") {
        setMenuOpen(false);
        document.querySelector<HTMLButtonElement>(".mobile-toggle")?.focus();
      }
    }
    const outside = (event: PointerEvent) => {
      if (event.target instanceof Element && !event.target.closest(".masthead"))
        setMenuOpen(false);
    };
    window.addEventListener("keydown", dismiss);
    window.addEventListener("pointerdown", outside);
    return () => {
      window.removeEventListener("keydown", dismiss);
      window.removeEventListener("pointerdown", outside);
    };
  }, [menuOpen]);
  const [pending, setPending] = useState<RouteState | null>(null);
  function navigate(page: RouteName, detail?: string) {
    setMenuOpen(false);
    go(page, detail);
  }
  function begin(page: RouteName, detail?: string) {
    if (!user) {
      setPending({ page, detail });
      setModal("account");
    } else navigate(page, detail);
  }
  function close() {
    setModal(null);
    setPending(null);
  }
  async function signedIn() {
    await refresh();
    setModal(null);
    if (pending) navigate(pending.page, pending.detail);
    setPending(null);
  }
  async function logout() {
    try {
      await signOut();
      ++sessionVersion.current;
      setSession(null);
      navigate("overview");
      await refresh();
      setNotice("Signed out.");
    } catch {
      setNotice("Sign-out failed. Please try again.");
    }
  }
  const isCoordinator = user?.role === "Coordinator",
    isBuyer = user?.role === "Buyer";
  const accessible = (id: RouteName) =>
    !user ||
    id === "overview" ||
    isCoordinator ||
    (isBuyer && ["quotes", "orders"].includes(id));
  const title =
    menu.find((item) => item.id === route.page)?.title || "Overview";
  const detailTitle =
    route.detail === "new"
      ? "New plan"
      : route.detail
        ? "Plan #" + route.detail
        : "";
  const sectionCopy =
    route.page === "plans"
      ? "Manage assigned requests and pooled shipments."
      : route.page === "quotes"
        ? "Review quote versions, prices and buyer consent."
        : "View confirmed orders and shipment milestones.";
  const displayTools = tools.filter((t) => accessible(t.id));
  function showAccount() {
    setPending(null);
    setModal("account");
  }
  return (
    <div className="app-shell">
      <a
        className="skip"
        href="#workspace-content"
        onClick={(e) => {
          e.preventDefault();
          document.getElementById("workspace-content")?.focus();
        }}
      >
        Skip to content
      </a>
      <header className="masthead">
        <div className="masthead-inner">
          <a
            className="brand"
            href="#overview"
            onClick={() => setMenuOpen(false)}
          >
            <span className="brand-mark">
              <Wheat size={25} strokeWidth={1.8} />
            </span>
            <span>HarvestBridge</span>
          </a>
          <nav
            id="workspace-navigation"
            aria-label="Main navigation"
            className={"main-nav" + (menuOpen ? " opened" : "")}
          >
            {menu
              .filter((item) => accessible(item.id))
              .map((item) => (
                <a
                  key={item.id}
                  className="nav-item"
                  href={"#" + item.id}
                  aria-current={route.page === item.id ? "page" : undefined}
                  onClick={() => setMenuOpen(false)}
                >
                  <item.icon size={16} strokeWidth={1.8} />
                  {item.title}
                </a>
              ))}
            {route.page !== "overview" && (
              <button
                className="header-guide"
                aria-label="Workflow guide"
                title="Workflow guide"
                onClick={() => {
                  setMenuOpen(false);
                  setModal("guide");
                }}
              >
                <BookOpen size={17} />
                <span>Workflow guide</span>
              </button>
            )}
          </nav>
          <div className="header-actions">
            {user ? (
              <div className="account-menu">
                <UserRound size={16} />
                <span>{user.displayName}</span>
                <button
                  aria-label="Sign out"
                  title="Sign out"
                  onClick={() => void logout()}
                >
                  <LogOut size={16} />
                </button>
              </div>
            ) : (
              <button className="login-button" onClick={showAccount}>
                <LogIn size={15} />
                Sign in
              </button>
            )}
            <button
              className="mobile-toggle"
              type="button"
              aria-expanded={menuOpen}
              aria-controls="workspace-navigation"
              aria-label={menuOpen ? "Close navigation" : "Open navigation"}
              onClick={() => setMenuOpen((open) => !open)}
            >
              {menuOpen ? <X size={21} /> : <Menu size={21} />}
            </button>
          </div>
        </div>
      </header>
      <main
        id="workspace-content"
        className={"workspace" + (route.page === "overview" ? " overview" : "")}
        tabIndex={-1}
      >
        {sessionError && (
          <div className="warning" role="alert">
            {sessionError}
            <button onClick={() => void refresh()}>Retry</button>
          </div>
        )}
        {route.page === "overview" ? (
          <>
            <section className="hero" aria-labelledby="overview-title">
              <div className="hero-photo" aria-hidden="true" />
              <div className="hero-inner">
                <div className="hero-copy">
                  <div className="hero-date">
                    <CalendarDays size={14} />
                    <span>{date || "Cooperative workspace"}</span>
                  </div>
                  <h1 id="overview-title">
                    Cooperative <em>overview</em>
                  </h1>
                  <p>
                    Plan shared shipments, manage buyer quotes and follow orders
                    across the cooperative.
                  </p>
                  <div className="hero-actions">
                    {!user || isCoordinator ? (
                      <button
                        className="hero-action"
                        onClick={() => begin("plans", "new")}
                      >
                        Create a plan <ArrowRight size={17} />
                      </button>
                    ) : isBuyer ? (
                      <button
                        className="hero-action"
                        onClick={() => navigate("quotes")}
                      >
                        <FileText size={16} />
                        View my quotes
                      </button>
                    ) : (
                      <button
                        className="hero-action"
                        onClick={() => setModal("guide")}
                      >
                        <BookOpen size={16} />
                        Workflow guide
                      </button>
                    )}
                    {(!user || isCoordinator || isBuyer) && (
                      <button
                        className="hero-guide"
                        onClick={() => setModal("guide")}
                      >
                        <BookOpen size={16} /> Workflow guide
                      </button>
                    )}
                  </div>
                </div>
              </div>
            </section>
            {displayTools.length > 0 && (
              <section className="tool-section">
                <div className="section-heading">
                  <h2>Workspace tools</h2>
                  <span aria-hidden="true" />
                </div>
                <div className="tool-grid">
                  {displayTools.map((t) => (
                    <button
                      className="tool-card"
                      key={t.id}
                      onClick={() => begin(t.id)}
                    >
                      <span className="tool-photo">
                        <img
                          src={"/images/" + t.photo + ".webp"}
                          width="960"
                          height="400"
                          alt=""
                        />
                      </span>
                      <span className="tool-content">
                        <span className="tool-label">
                          <t.icon size={18} strokeWidth={1.7} />
                          <strong>{t.title}</strong>
                        </span>
                        <span className="tool-copy">{t.copy}</span>
                        <span className="tool-arrow">
                          <ArrowUpRight size={17} />
                        </span>
                      </span>
                    </button>
                  ))}
                </div>
              </section>
            )}
            <div className="overview-bottom">
              {!user || isCoordinator ? (
                <PlanList
                  key={user?.id || "public"}
                  authenticated={!!isCoordinator}
                  overview
                  onOpen={(id) => navigate("plans", id)}
                  onCreate={() => begin("plans", "new")}
                  onAll={() => begin("plans")}
                  onSignIn={showAccount}
                />
              ) : (
                <section className="panel">
                  <div className="panel-head">
                    <h2>{isBuyer ? "Your orders" : "Your account"}</h2>
                  </div>
                  <PanelMessage
                    title={isBuyer ? "Buyer order history" : user.displayName}
                    text={
                      isBuyer
                        ? "Review your confirmed shipments and their milestones."
                        : "You are signed in as " + user.role + "."
                    }
                    action={isBuyer ? "View orders" : undefined}
                    onAction={() => navigate("orders")}
                  />
                </section>
              )}
              <section className="guide-panel">
                <div className="panel-title">
                  <span className="section-icon">
                    <BookOpen size={18} />
                  </span>
                  <h2>Shipment workflow</h2>
                </div>
                <ol>
                  {guide.map(([name], i) => (
                    <li key={name}>
                      <span>
                        {i === 0 ? (
                          <ClipboardList size={15} />
                        ) : i === 1 ? (
                          <FileText size={15} />
                        ) : (
                          <Check size={15} />
                        )}
                      </span>
                      {name}
                    </li>
                  ))}
                </ol>
                <button
                  className="text-button"
                  onClick={() => setModal("guide")}
                >
                  Open guide <ArrowRight size={14} />
                </button>
              </section>
            </div>
          </>
        ) : (
          <>
            <div className="page-heading">
              {route.detail && (
                <button className="back-link" onClick={() => navigate("plans")}>
                  <ArrowLeft size={15} />
                  Shipment plans
                </button>
              )}
              <div>
                <div>
                  <h1>{detailTitle || title}</h1>
                  {!route.detail && <p>{sectionCopy}</p>}
                </div>
                {isCoordinator && route.page === "plans" && !route.detail && (
                  <button
                    className="primary"
                    onClick={() => navigate("plans", "new")}
                  >
                    <Plus size={16} />
                    Create a plan
                  </button>
                )}
              </div>
            </div>
            {!user ? (
              <section className="panel">
                <PanelMessage
                  locked
                  title={
                    checking
                      ? "Checking your session…"
                      : "Sign in to open this workspace"
                  }
                  text={
                    !checking
                      ? "Use your cooperative account to access private records."
                      : undefined
                  }
                  action={checking ? undefined : "Sign in"}
                  onAction={showAccount}
                />
              </section>
            ) : !accessible(route.page) ? (
              <section className="panel">
                <PanelMessage
                  title="This workspace is restricted"
                  text={"Your current role is " + user.role + "."}
                  action="Back to overview"
                  onAction={() => navigate("overview")}
                />
              </section>
            ) : isBuyer ? (
              <BuyerWorkspace
                key={user.id}
                view={route.page === "quotes" ? "quotes" : "orders"}
              />
            ) : route.page === "plans" && route.detail ? (
              <CoordinatorPlanning
                key={user.id + ":" + route.detail}
                planId={route.detail === "new" ? null : route.detail}
                onPlanChange={(id) => navigate("plans", id || undefined)}
                onNotify={setNotice}
              />
            ) : route.page === "plans" ? (
              <PlanList
                key={user.id}
                authenticated
                onOpen={(id) => navigate("plans", id)}
                onCreate={() => navigate("plans", "new")}
                onAll={() => navigate("plans")}
                onSignIn={showAccount}
              />
            ) : route.page === "quotes" ? (
              <CoordinatorQuotes
                key={user.id}
                onPlan={(id) => navigate("plans", id)}
              />
            ) : (
              <OrdersList
                key={user.id}
                onPlan={(id) => navigate("plans", id)}
              />
            )}
          </>
        )}
      </main>
      {modal === "account" && (
        <Modal label="Account access" onClose={close}>
          <AccountPanel
            onAuthenticated={() => void signedIn()}
            onClose={close}
          />
        </Modal>
      )}
      {modal === "guide" && (
        <Modal
          label="Shipment workflow guide"
          onClose={close}
          panelClass="guide-dialog"
        >
          <div className="guide-heading">
            <span className="tool-icon">
              <BookOpen size={22} />
            </span>
            <button className="row-go" aria-label="Close guide" onClick={close}>
              <X size={19} />
            </button>
          </div>
          <h2>Shipment workflow</h2>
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
      {notice && (
        <div className="toast" role="status">
          <CircleHelp size={16} />
          {notice}
          <button
            aria-label="Dismiss notification"
            onClick={() => setNotice("")}
          >
            <X size={15} />
          </button>
        </div>
      )}
    </div>
  );
}
