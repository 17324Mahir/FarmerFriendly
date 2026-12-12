// Read-only snapshots of different stages in docs/acceptance.md. No cookies, writes or real locations.
import type { ParticipantRole } from "./api";

const crop = { cropId: "1", gradeId: "2", cropName: "Tomatoes", gradeCode: "A" };
const destination = "Dhaka wholesale market";
const pickupStartUtc = "2030-11-29T04:00:00Z",
  pickupEndUtc = "2030-11-29T06:00:00Z";
const deliveryStartUtc = "2030-12-01T06:00:00Z",
  deliveryEndUtc = "2030-12-01T08:00:00Z";
const storageFrom = "2030-11-30",
  storageUntil = "2030-12-01";
const version = { etag: '"sample"' };
const lots = ["400000", "300000", "200000"].map((availableG, i) => ({
  ...crop,
  ...version,
  lotId: String(11 + i),
  farmLabel: "Farm " + (i + 1),
  availableG,
  pricePerKg: "100.00",
  paymentTerm: ["CashOnDelivery", "ProduceAdvance", "FreightOnlyAdvance"][i],
  advancePercent: i === 1 ? "30.00" : null,
  pickupStartUtc,
  pickupEndUtc,
  pickupPoint: "Cooperative collection",
  packingDetails: "Crates",
  publicationState: "Published",
}));
const requests = ["500000", "300000"].map((requestedG, i) => ({
  ...crop,
  ...version,
  requestId: String(101 + i),
  requestedG,
  destination,
  deliveryStartUtc,
  deliveryEndUtc,
  revision: 1,
  status: "Open",
  storageFrom: i ? storageFrom : null,
  storageUntil: i ? storageUntil : null,
  lotIds: [],
}));
const trip = {
  ...version,
  tripId: "21",
  destination,
  pickupFromUtc: pickupStartUtc,
  pickupToUtc: pickupEndUtc,
  deliverFromUtc: deliveryStartUtc,
  deliverToUtc: deliveryEndUtc,
  vehicleId: "1",
  maxGrossG: "1000000",
  maxCrates: 50,
  freeGrossG: "120000",
  freeCrates: 10,
  fareBudgetBdt: "4000.00",
  status: "Open",
  planIds: ["31"],
};
const bay = {
  ...version,
  bayId: "1",
  code: "Bay 1",
  location: "Cooperative collection",
  days: [
    {
      ...version,
      localDate: storageFrom,
      bayDayId: "71",
      maxGrossG: "330000",
      maxCrates: 15,
      freeGrossG: "330000",
      freeCrates: 15,
      profileId: "1",
      profileCode: "VentilatedCrates",
    },
  ],
};
const plan = {
  planId: "31",
  tripId: "21",
  state: "Quoted",
  round: 1,
  requests: requests.map((r, i) => ({
    requestId: r.requestId,
    quoteVersionId: String(41 + i),
    accepted: i === 1,
  })),
};
const quotes = plan.requests.map((member, i) => {
  const lines = (
    i
      ? [
          [200, 220, 10, 0, 200],
          [100, 110, 5, 3000, 100],
        ]
      : [
          [200, 220, 10, 0, 0],
          [150, 164, 7, 4500, 0],
          [150, 166, 8, 750, 0],
        ]
  ).map(([net, gross, crates, advance, storage], j) => {
    const lot = lots[j],
      id = String(1 + j + 3 * i);
    return {
      ...lot,
      orderLineId: id,
      quoteLineId: id,
      termCode: lot.paymentTerm,
      produceAdvancePct: lot.advancePercent,
      pricePerKgBdt: lot.pricePerKg,
      netG: String(net * 1000),
      grossG: String(gross * 1000),
      crates,
      produceValueBdt: (net * 100).toFixed(2),
      freightShareBdt: (net * 5).toFixed(2),
      advanceDueBdt: advance.toFixed(2),
      storageFeeBdt: storage.toFixed(2),
      storageDays: storage
        ? [{ bayId: "1", bayDayId: "71", date: storageFrom, feeBdt: storage.toFixed(2) }]
        : [],
    };
  });
  return {
    ...member,
    planId: "31",
    tripId: "21",
    round: 1,
    buyerId: 2 + i,
    destination,
    deliveryStartUtc,
    deliveryEndUtc,
    lines,
    fareOfferId: "52",
    issuedAtUtc: pickupStartUtc,
    produceValueBdt: i ? "30000.00" : "50000.00",
    freightShareBdt: i ? "1500.00" : "2500.00",
    storageFeeBdt: i ? "300.00" : "0.00",
    totalBdt: i ? "31800.00" : "52500.00",
    dueNowBdt: i ? "3000.00" : "5250.00",
    expectedDeliveryBalanceBdt: i ? "28800.00" : "47250.00",
  };
});
const orders = quotes.map((q, i) => ({
  ...q,
  orderId: String(701 + i),
  state: "Confirmed",
  confirmedAtUtc: pickupStartUtc,
  milestones: q.lines.flatMap((l) =>
    ["Confirmed", "Collected", ...(i ? ["InStorage", "StorageReleased"] : []), "Dispatched"].map(
      (kind) => ({
        orderLineId: l.orderLineId,
        kind,
        atUtc:
          kind === "Dispatched"
            ? deliveryStartUtc
            : kind === "InStorage"
              ? storageFrom + "T00:00:00Z"
              : kind === "StorageReleased"
                ? storageUntil + "T00:00:00Z"
                : pickupStartUtc,
      }),
    ),
  ),
  settlement: {
    receiptIssued: false,
    balanceDueBdt: null,
    advancesPaidBdt: q.dueNowBdt,
    refundableCreditBdt: "0.00",
    lines: q.lines.map((l) => ({ ...l, dispatchedG: l.netG })),
  },
}));
function page(items: unknown[]) {
  return { items, nextCursor: null };
}
export function sample(path: string, role: ParticipantRole): unknown {
  const url = new URL(path, "https://sample.invalid"),
    p = url.pathname.slice("/api/v1".length);
  const filter = (field: string, value: string) =>
    !url.searchParams.get(field) || url.searchParams.get(field) === value;
  const overlaps = (from: string, until: string, start: string, end: string) => {
    const lower = url.searchParams.get(from);
    const upper = url.searchParams.get(until);
    return (!lower || Date.parse(end) > Date.parse(lower)) && (!upper || Date.parse(start) < Date.parse(upper));
  };
  const buyer = role === "Buyer";
  if (p === "/lots")
    return page(
      lots.filter(
        (l) =>
          filter("cropId", l.cropId) &&
          filter("gradeId", l.gradeId) &&
          overlaps("pickupFromUtc", "pickupUntilUtc", l.pickupStartUtc, l.pickupEndUtc),
      ),
    );
  if (p === "/farmers/1/lots") return page([lots[0]]);
  if (p === "/requests") return page(buyer ? requests.slice(0, 1) : requests);
  if (p === "/plans") return page([plan]);
  if (p === "/plans/31") return plan;
  if (p === "/orders") return page(buyer ? orders.slice(0, 1) : orders);
  const dispatched = { ...trip, status: "Dispatched" };
  if (p === "/trips") {
    const match = destination.toLowerCase().includes((url.searchParams.get("destination") || "").toLowerCase())
      && overlaps("deliverFromUtc", "deliverToUtc", trip.deliverFromUtc, trip.deliverToUtc);
    if (!match) return page([]);
    return page([role === "Coordinator" ? dispatched : trip]);
  }
  if (p === "/driver/trips") return page([dispatched]);
  if (role === "Coordinator" && p === "/trips/21/latest-position")
    return {
      available: true,
      capturedAtUtc: "2030-12-01T05:00:00Z",
      latitude: 24.2,
      longitude: 90.4,
      accuracyM: 30,
    };
  if (p === "/storage-bays") return page([bay]);
  if (p === "/trips/21/fare-requests")
    return page([{ planId: "31", revision: 1, amountBdt: "4000.00", fareOfferId: "52" }]);
  if (p === "/trips/21/manifest")
    return page(quotes.flatMap((q) => q.lines.map((l) => ({ ...l, state: "Held" }))));
  if (p === "/storage-bays/1/arrivals")
    return page(
      quotes[1].lines.map((l) => ({
        ...l,
        profileId: "1",
        profileCode: "VentilatedCrates",
        checklist: ["Crates ventilated", "Packing intact"],
        state: "Held",
        storageFrom,
        storageUntil,
      })),
    );
  for (const lot of lots) if (p === "/lots/" + lot.lotId) return lot;
  for (const [i, r] of requests.entries()) {
    if (buyer && i !== 0) continue;
    if (p === "/requests/" + r.requestId) return r;
    if (p === "/requests/" + r.requestId + "/quotes") return page([quotes[i]]);
    if (p === "/quote-versions/" + quotes[i].quoteVersionId) return quotes[i];
    const o = "/orders/" + orders[i].orderId;
    if (p === o) return orders[i];
    if (p === o + "/settlement") return orders[i].settlement;
    if (p === o + "/disputes") return page([]);
  }
  throw new Error("This record is outside the sample shipment. Use the listed records to explore.");
}
