import { useState } from "react";
import Image from "next/image";
import {
  ArrowLeft,
  ArrowRight,
  ArrowUpRight,
  BookOpen,
  ClipboardList,
  Route,
  ShieldCheck,
  ShoppingBasket,
  Sprout,
  Truck,
  Warehouse,
  SteeringWheel,
  type LucideIcon,
} from "lucide-react";
import { roles, type ParticipantRole } from "@/lib/api";
import { PlanList } from "./Records";
import { SampleShipment } from "./SampleShipment";

const gallery = [
  ["cooperative-fields", "Rows of vegetables and rice fields in the afternoon sun"],
  ["shipment-harvest", "A farmer sorting harvested tomatoes in a woven basket"],
  ["buyer-ledger", "Recording the weight of fresh produce at a market scale"],
  ["order-truck", "A truck carrying crates of produce on a country road"],
];
const workspaceGroups = {
  workspaces: "Farm & trade",
  "workspaces/logistics": "Logistics",
  "workspaces/admin": "Admin",
};
type WorkspaceGroup = keyof typeof workspaceGroups;
type Profile = { role: ParticipantRole; group: WorkspaceGroup; photo: number; icon: LucideIcon; copy: string; start: string };
const profiles: Profile[] = [
  {
    role: "Farmer",
    group: "workspaces",
    photo: 1,
    icon: Sprout,
    copy: "List produce and update available stock.",
    start: "lots",
  },
  {
    role: "Buyer",
    group: "workspaces",
    photo: 2,
    icon: ShoppingBasket,
    copy: "Request produce and review your quotes.",
    start: "market",
  },
  {
    role: "Coordinator",
    group: "workspaces",
    photo: 3,
    icon: Route,
    copy: "Group requests and plan shared deliveries.",
    start: "requests",
  },
  {
    role: "TransportOperator",
    group: "workspaces/logistics",
    photo: 3,
    icon: Truck,
    copy: "Set fares and record pickups and dispatches.",
    start: "trips",
  },
  {
    role: "StorageOperator",
    group: "workspaces/logistics",
    photo: 1,
    icon: Warehouse,
    copy: "Manage bay space and incoming produce.",
    start: "storage",
  },
  {
    role: "Driver",
    group: "workspaces/logistics",
    photo: 0,
    icon: SteeringWheel,
    copy: "See assigned trips and control location sharing.",
    start: "driving",
  },
  {
    role: "Admin",
    group: "workspaces/admin",
    photo: 2,
    icon: ShieldCheck,
    copy: "Review participant accounts and coordinator setup.",
    start: "participants",
  },
];
export const previewLink = (role: ParticipantRole) =>
  "?preview=" + role + "#" + profiles.find((p) => p.role === role)!.start;

export function Gallery() {
  const [slide, setSlide] = useState(0);
  const [file, alt] = gallery[slide];
  return (
    <figure className="gallery" aria-label="Cooperative photo gallery">
      <Image src={"/images/" + file + ".webp"} alt={alt} fill unoptimized preload className="photo" />
      <figcaption>
        <span aria-live="polite" aria-atomic="true" className="counter">
          0{slide + 1}
          <span className="sr-only"> of </span>
          <span className="progress" aria-hidden="true">
            <i style={{ transform: "scaleX(" + (slide + 1) / gallery.length + ")" }} />
          </span>
          04<span className="sr-only">{alt}</span>
        </span>
        <span className="photo-controls">
          <button
            aria-label="Previous photograph"
            onClick={() => setSlide((slide + gallery.length - 1) % gallery.length)}
          >
            <ArrowLeft size={21} />
          </button>
          <button aria-label="Next photograph" onClick={() => setSlide((slide + 1) % gallery.length)}>
            <ArrowRight size={21} />
          </button>
        </span>
      </figcaption>
    </figure>
  );
}

export function PublicHome({
  hash,
  onGuide,
  onJoin,
  onSignIn,
  onPrivate,
}: {
  hash: string;
  onGuide: () => void;
  onJoin: () => void;
  onSignIn: () => void;
  onPrivate: (hash: string) => void;
}) {
  const group = Object.hasOwn(workspaceGroups, hash) ? hash : "workspaces";
  return (
    <>
      <section className="welcome container">
        <div className="intro">
          <h1 id="overview-title">
            Many farms.
            <br />
            One delivery.
          </h1>
          <p>
            Buy fresh produce from local farms across Bangladesh and share delivery costs with other buyers.
          </p>
          <div className="actions">
            <a className="primary" href="#market">
              Browse produce <ArrowRight size={19} />
            </a>
            <button className="secondary" onClick={onGuide}>
              <BookOpen size={18} /> How it works
            </button>
          </div>
        </div>
        <Gallery />
      </section>
      <section id="workspaces" className="role-section">
        <div className="container">
          <div className="section-head">
            <h2>Explore workspaces</h2>
            <nav className="tabs" aria-label="Workspace groups">
              {Object.entries(workspaceGroups).map(([key, label]) => (
                <a key={key} href={"#" + key} aria-current={group === key ? "page" : undefined}>
                  {label}
                </a>
              ))}
            </nav>
          </div>
          <div className="roles">
            {profiles
              .filter((profile) => profile.group === group)
              .map(({ role, icon: Icon, photo, copy }) => (
                <a
                  key={role}
                  className="profile"
                  href={previewLink(role)}
                  aria-label={"Preview " + roles[role] + " workspace"}
                >
                  <div className="role-photo">
                    <Image
                      src={"/images/" + gallery[photo][0] + ".webp"}
                      unoptimized
                      fill
                      alt=""
                      className="photo"
                    />
                  </div>
                  <div className="role-title">
                    <Icon size={24} />
                    <h3>{roles[role]}</h3>
                    <ArrowUpRight size={22} />
                  </div>
                  <p>{copy}</p>
                </a>
              ))}
          </div>
          <div className="role-note">
            <p>Choose a role to explore sample records.</p>
            <button className="link" onClick={onJoin}>
              Join the cooperative
            </button>
          </div>
        </div>
      </section>
      <SampleShipment />
      <section className="quick-section container">
        <div>
          <h2>Shipment tools</h2>
          <p>Sign in to open your cooperative records.</p>
        </div>
        <div className="quick-list">
          {[
            ["plans/new", "Create a plan"],
            ["plans", "Shipment plans"],
            ["quotes", "Buyer quotes"],
            ["orders", "Order tracking"],
          ].map(([key, label]) => (
            <a
              key={key}
              href={"#" + key}
              onClick={(event) => {
                event.preventDefault();
                onPrivate(key);
              }}
            >
              {label}
              <ArrowUpRight size={18} />
            </a>
          ))}
        </div>
        <button className="secondary" onClick={onSignIn}>
          Sign in
        </button>
      </section>
    </>
  );
}

export function MemberHome({
  role,
  date,
  name,
  onGuide,
  links,
}: {
  role: ParticipantRole;
  date: string;
  name: string;
  onGuide: () => void;
  links: { slug: string; title: string; description: string }[];
}) {
  const profile = profiles.find((p) => p.role === role);
  const start = profile?.start ?? "participants";
  return (
    <div className="container member">
      <div className="member-top">
        <div>
          <h1>{roles[role]} workspace</h1>
          <p>
            {name} <span>/</span> {date}
          </p>
          <a className="primary" href={role === "Coordinator" ? "#plans/new" : "#" + start}>
            {role === "Coordinator" ? "Create a plan" : links.find((l) => l.slug === start)?.title}
            <ArrowRight size={18} />
          </a>
        </div>
        <div className="member-photo">
          <Image
            src={"/images/" + gallery[profile?.photo ?? 2][0] + ".webp"}
            unoptimized
            fill
            alt=""
            className="photo"
          />
        </div>
      </div>
      <div className="work-index">
        <section>
          <h2>Workspace tools</h2>
          <div className="quick-list">
            {links.map((l) => (
              <a key={l.slug} href={"#" + l.slug}>
                <span>
                  <strong>{l.title}</strong>
                  <small>{l.description}</small>
                </span>
                <ArrowUpRight size={18} />
              </a>
            ))}
          </div>
        </section>
        {role === "Coordinator" ? (
          <PlanList
            overview
            authenticated
            onOpen={(id) => {
              location.hash = "plans/" + id;
            }}
            onCreate={() => {
              location.hash = "plans/new";
            }}
            onAll={() => {
              location.hash = "plans";
            }}
            onSignIn={onGuide}
          />
        ) : profile && (
          <section>
            <h2>Shipment workflow</h2>
            <p>{profile.copy}</p>
            <button className="secondary" onClick={onGuide}>
              <ClipboardList size={18} /> Workflow guide
            </button>
          </section>
        )}
      </div>
    </div>
  );
}
