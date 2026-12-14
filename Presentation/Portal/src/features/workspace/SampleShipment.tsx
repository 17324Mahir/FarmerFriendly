import { ArrowUpRight } from "lucide-react";

const stages = [
  { title: "Request a delivery", detail: "Buyer requests", href: "?preview=Buyer#requests" },
  { title: "Prepare a shared shipment", detail: "Coordinator plan #31", href: "?preview=Coordinator#plans/31" },
  { title: "Review a quote", detail: "Buyer request #101", href: "?preview=Buyer#quotes/101" },
  { title: "Track a dispatch", detail: "Coordinator trip board", href: "?preview=Coordinator#trips" },
  { title: "Record what arrived", detail: "Receiving on order #701", href: "?preview=Buyer#orders/701" },
  { title: "Review settlement", detail: "Receipt, exports and disputes on order #703", href: "?preview=Buyer#orders/703" },
  { title: "Review a shipment issue", detail: "Coordinator plan #32", href: "?preview=Coordinator#plans/32" },
];

export function SampleShipment() {
  return (
    <section id="sample-shipment" className="quick-section sample-shipment container" aria-labelledby="sample-title">
      <div>
        <h2 id="sample-title">Follow a sample shipment</h2>
        <p>Explore the delivery from the buyer’s request through dispatch, receiving and settlement.</p>
      </div>
      <nav className="quick-list" aria-label="Sample shipment stages">
        {stages.map(({ title, detail, href }) => (
          <a key={href} href={href}>
            <span>
              {title}
              <small>{detail}</small>
            </span>
            <ArrowUpRight size={18} aria-hidden />
          </a>
        ))}
      </nav>
    </section>
  );
}
