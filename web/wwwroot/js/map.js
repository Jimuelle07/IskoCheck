// Campus map: Leaflet pins, full window popups, suspension banner, and live refresh.

document.addEventListener("DOMContentLoaded", () => {
    const mapContainer = document.getElementById("campus-map");
    if (!mapContainer) {
        return;
    }

    const pinsUrl = mapContainer.dataset.pinsUrl;
    if (!pinsUrl) {
        console.error("Missing data-pins-url on #campus-map.");
        return;
    }

    const bannerEl = document.getElementById("map-suspension-banner");

    const [south, west, north, east] = mapContainer.dataset.bounds.split(",").map(Number);
    const bounds = L.latLngBounds([south, west], [north, east]);
    const map = L.map(mapContainer, { maxBoundsViscosity: 1.0, maxZoom: 19 });
    // Panning stays within half a screen of the campus view at the minimum zoom. The slack is sized from the
    // screen, not the campus box, so a tall popup at an edge pin can still auto-pan into view on narrow phones.
    function lockToCampus() {
        const zoom = map.getBoundsZoom(bounds);
        map.setMinZoom(zoom);
        const centre = map.project(bounds.getCenter(), zoom);
        const size = map.getSize();
        map.setMaxBounds(L.latLngBounds(
            map.unproject(centre.add([-size.x, size.y]), zoom),
            map.unproject(centre.add([size.x, -size.y]), zoom)));
    }
    map.fitBounds(bounds);
    lockToCampus();
    map.on("resize", lockToCampus);

    L.tileLayer("https://tile.openstreetmap.org/{z}/{x}/{y}.png", {
        attribution: "© OpenStreetMap contributors",
        maxZoom: 19
    }).addTo(map);

    const pinClassByState = {
        Open: "map-pin--open",
        Limited: "map-pin--limited",
        Closed: "map-pin--closed",
        Unconfirmed: "map-pin--unconfirmed",
        Suspended: "map-pin--suspended"
    };

    const stateClassSuffix = {
        Open: "open",
        Limited: "limited",
        Closed: "closed",
        Unconfirmed: "unconfirmed",
        Suspended: "suspended"
    };

    const markers = L.layerGroup().addTo(map);
    // Match MapController.WorstState: suspension overrides the most favourable state.
    const statePriority = { Suspended: 0, Open: 1, Limited: 2, Closed: 3, Unconfirmed: 4 };

    function createPinIcon(worstState) {
        const stateClass = pinClassByState[worstState] ?? "map-pin--unconfirmed";
        return L.divIcon({
            className: `map-pin ${stateClass}`,
            iconSize: [26, 26]
        });
    }

    function buildPopupContent(group, building) {
        const container = document.createElement("div");
        container.className = "map-popup";

        if (building) {
            const heading = document.createElement("h2");
            heading.className = "map-popup__building";
            heading.textContent = building;
            container.appendChild(heading);
        }

        group.offices.forEach((pin) => {
            container.appendChild(buildOfficePopupContent(pin, building ? "h3" : "h2"));
        });
        return container;
    }

    function buildOfficePopupContent(pin, headingTag) {
        const container = document.createElement("section");
        container.className = "map-popup__office-group";

        const heading = document.createElement(headingTag);
        heading.className = "map-popup__office";
        heading.textContent = pin.name ?? "";
        container.appendChild(heading);

        const stateBadge = document.createElement("span");
        const suffix = stateClassSuffix[pin.worstState] ?? "unconfirmed";
        stateBadge.className = `map-popup__state map-popup__state--${suffix}`;
        stateBadge.textContent = pin.worstState || "Unconfirmed";
        container.appendChild(stateBadge);

        const windows = Array.isArray(pin.windows) ? pin.windows : [];
        windows.forEach((w) => {
            const section = document.createElement("section");
            section.className = "map-popup__window";

            const head = document.createElement("div");
            head.className = "map-popup__window-head";

            const nameEl = document.createElement("strong");
            nameEl.className = "map-popup__window-name";
            nameEl.textContent = w.name ?? "";
            head.appendChild(nameEl);

            const suffix = stateClassSuffix[w.displayState] ?? "unconfirmed";
            const stateBadge = document.createElement("span");
            stateBadge.className = `map-popup__state map-popup__state--${suffix}`;
            stateBadge.textContent = w.label || w.displayState || "";
            head.appendChild(stateBadge);

            section.appendChild(head);

            const metaParts = [w.source, w.age].filter((p) => typeof p === "string" && p.trim().length > 0);
            if (metaParts.length > 0) {
                const metaEl = document.createElement("p");
                metaEl.className = "map-popup__meta";
                metaEl.textContent = metaParts.join(" · ");
                section.appendChild(metaEl);
            }

            if (typeof w.note === "string" && w.note.trim().length > 0) {
                const noteEl = document.createElement("p");
                noteEl.className = "map-popup__note";
                noteEl.textContent = w.note;
                section.appendChild(noteEl);
            }

            if (w.cutoff === true) {
                const cutoffEl = document.createElement("p");
                cutoffEl.className = "map-popup__cutoff cutoff";
                cutoffEl.textContent = "Queue cut-off reached";
                section.appendChild(cutoffEl);
            }

            const studentBlock = document.createElement("div");
            studentBlock.className = "map-popup__student";

            const studentText = document.createElement("p");
            studentText.className = "map-popup__student-text";

            const studentLabel = document.createElement("span");
            studentLabel.className = "map-popup__student-label";
            studentLabel.textContent = "Student-reported: ";
            studentText.appendChild(studentLabel);

            const studentValue = document.createTextNode(
                (typeof w.studentReport === "string" && w.studentReport.trim().length > 0)
                    ? w.studentReport
                    : "No recent student reports"
            );
            studentText.appendChild(studentValue);
            studentBlock.appendChild(studentText);

            if (w.id !== undefined && w.id !== null) {
                const detailsLink = document.createElement("a");
                detailsLink.className = "map-popup__details";
                detailsLink.href = `/Window/${encodeURIComponent(w.id)}`;
                detailsLink.textContent = "Details";
                studentBlock.appendChild(detailsLink);
            }

            section.appendChild(studentBlock);

            container.appendChild(section);
        });

        return container;
    }

    function updateSuspensionBanner(pins) {
        if (!bannerEl) {
            return;
        }

        const activePin = Array.isArray(pins)
            ? pins.find((p) => p && p.suspension != null)
            : null;
        const suspension = activePin ? activePin.suspension : null;

        if (!suspension) {
            bannerEl.replaceChildren();
            bannerEl.hidden = true;
            return;
        }

        const fragment = document.createDocumentFragment();

        const heading = document.createElement("strong");
        const sourceKind = suspension.type ? ` · ${suspension.type}` : "";
        heading.textContent = `Official suspension${sourceKind}`;
        fragment.appendChild(heading);

        if (typeof suspension.title === "string" && suspension.title.trim().length > 0) {
            const titleEl = document.createElement("div");
            titleEl.textContent = suspension.title;
            fragment.appendChild(titleEl);
        }

        if (typeof suspension.age === "string" && suspension.age.trim().length > 0) {
            const ageEl = document.createElement("small");
            ageEl.textContent = suspension.age;
            fragment.appendChild(ageEl);
        }

        if (typeof suspension.sourceUrl === "string" &&
            (suspension.sourceUrl.startsWith("http://") || suspension.sourceUrl.startsWith("https://"))) {
            const link = document.createElement("a");
            link.className = "d-block mt-1";
            link.href = suspension.sourceUrl;
            link.rel = "noopener noreferrer";
            link.target = "_blank";
            link.textContent = "View official announcement";
            fragment.appendChild(link);
        }

        bannerEl.replaceChildren(fragment);
        bannerEl.hidden = false;
    }

    function renderPins(pins) {
        if (!Array.isArray(pins)) {
            return;
        }

        updateSuspensionBanner(pins);

        const groups = new Map();
        pins.forEach((pin) => {
            if (typeof pin.lat !== "number" || typeof pin.lng !== "number" || pin.officeId == null) {
                return;
            }

            const key = `${pin.lat},${pin.lng}`;
            let group = groups.get(key);
            if (!group) {
                group = { lat: pin.lat, lng: pin.lng, offices: [], state: "Unconfirmed" };
                groups.set(key, group);
            }
            group.offices.push(pin);
            if ((statePriority[pin.worstState] ?? statePriority.Unconfirmed) < statePriority[group.state]) {
                group.state = pin.worstState;
            }
        });

        markers.clearLayers();
        groups.forEach((group) => {
            const first = group.offices[0];
            const building = typeof first.building === "string" && first.building.trim().length > 0
                && group.offices.every((pin) => pin.building === first.building)
                ? first.building
                : null;
            const count = group.offices.length;
            const label = `${building || first.name || ""} (${count} ${count === 1 ? "office" : "offices"})`;

            L.marker([group.lat, group.lng], {
                icon: createPinIcon(group.state),
                title: label,
                alt: label
            })
                .addTo(markers)
                .bindPopup(buildPopupContent(group, building), {
                    maxWidth: 270,
                    minWidth: 210,
                    autoPanPaddingTopLeft: L.point(48, 12),
                    autoPanPaddingBottomRight: L.point(12, 12)
                });
        });
    }

    let debounceTimer = null;
    let inFlight = false;
    let pending = false;
    let backstopTimer = null;

    function setBackstop(connected) {
        clearInterval(backstopTimer);
        backstopTimer = setInterval(fetchPins, connected ? 300000 : 60000);
    }

    async function fetchPins() {
        if (inFlight) {
            pending = true;
            return;
        }
        inFlight = true;
        try {
            const response = await fetch(pinsUrl, { cache: "no-store" });
            if (!response.ok) {
                console.warn("Failed to fetch pins:", response.status, response.statusText);
                return;
            }
            const pins = await response.json();
            renderPins(pins);
        } catch (err) {
            console.warn("Network error while fetching pins:", err);
        } finally {
            inFlight = false;
            if (pending) {
                pending = false;
                fetchPins();
            }
        }
    }

    function scheduleRefresh() {
        clearTimeout(debounceTimer);
        debounceTimer = setTimeout(fetchPins, 1000);
    }

    fetchPins();
    setBackstop(false);

    if (!window.signalR) {
        console.warn("SignalR client not loaded; map refreshes every 60 seconds only.");
        return;
    }

    // The Vercel rewrite strips WebSocket upgrades, so skip the doomed attempt there; no SSE (buffered by proxies).
    const transport = location.hostname.endsWith(".vercel.app")
        ? signalR.HttpTransportType.LongPolling
        : signalR.HttpTransportType.WebSockets | signalR.HttpTransportType.LongPolling;
    const connection = new signalR.HubConnectionBuilder()
        .withUrl("/hubs/status", { transport })
        .withAutomaticReconnect()
        .configureLogging(signalR.LogLevel.Warning)
        .build();

    connection.on("windowUpdated", scheduleRefresh);
    connection.on("suspensionChanged", scheduleRefresh);
    connection.on("boardChanged", scheduleRefresh);
    connection.onreconnecting(() => setBackstop(false));
    connection.onreconnected(() => {
        setBackstop(true);
        fetchPins();
    });

    let connectedOnce = false;
    function start() {
        connection.start()
            .then(() => {
                setBackstop(true);
                if (connectedOnce) {
                    fetchPins();
                }
                connectedOnce = true;
            })
            .catch(() => setTimeout(start, 10000));
    }

    connection.onclose(() => {
        setBackstop(false);
        setTimeout(start, 10000);
    });
    start();
});
