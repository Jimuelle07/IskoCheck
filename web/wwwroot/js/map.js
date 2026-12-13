// Campus map: Leaflet pins, office panel, suspension banner, and live refresh.

document.addEventListener("DOMContentLoaded", () => {
    const mapContainer = document.getElementById("campus-map");
    const panel = document.getElementById("map-office-panel");
    const panelHeading = document.getElementById("map-panel-heading");
    const panelBuilding = document.getElementById("map-panel-building");
    const panelChips = document.getElementById("map-panel-chips");
    const panelBoardLink = document.getElementById("map-panel-board-link");
    const panelCards = document.getElementById("map-panel-cards");
    const panelClose = document.getElementById("map-panel-close");
    if (!mapContainer || !panel || !panelHeading) return;

    const pinsUrl = mapContainer.dataset.pinsUrl;
    if (!pinsUrl) {
        console.error("Missing data-pins-url on #campus-map.");
        return;
    }

    const bannerEl = document.getElementById("map-suspension-banner");
    const [south, west, north, east] = mapContainer.dataset.bounds.split(",").map(Number);
    const bounds = L.latLngBounds([south, west], [north, east]);
    const map = L.map(mapContainer, { maxBoundsViscosity: 1.0, maxZoom: 19 });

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
        Open: "map-pin--open", Limited: "map-pin--limited", Closed: "map-pin--closed",
        Unconfirmed: "map-pin--unconfirmed", Suspended: "map-pin--suspended"
    };
    const statePriority = { Suspended: 0, Open: 1, Limited: 2, Closed: 3, Unconfirmed: 4 };
    const markers = L.layerGroup().addTo(map);
    let selectedOfficeId = null;
    let selectedPin = null;
    let selectedMarker = null;
    let cardsRequestId = 0;
    let debounceTimer = null;
    let inFlight = false;
    let pending = false;
    let backstopTimer = null;

    const pinGlyphs = {
        Open: '<path d="m12.5 21 3.2 3.2 6.8-7.2"/>',
        Limited: '<path d="M17 16.5v7"/><circle cx="17" cy="27" r="1.35" fill="white" stroke="none"/>',
        Closed: '<path d="m13 18 8 8m0-8-8 8"/>',
        Unconfirmed: '<path d="M14.2 19.5a3 3 0 1 1 5.1 2.1c-1.1 1-2.3 1.5-2.3 3.4"/><circle cx="17" cy="29" r="1.35" fill="white" stroke="none"/>',
        Suspended: '<path d="M14.5 18v9m5 0v-9"/>'
    };

    function pinSvg(state) {
        return `<svg class="map-pin__svg" viewBox="0 0 34 44" aria-hidden="true" focusable="false"><path class="map-pin__body" d="M17 42S3 25.4 3 16.8a14 14 0 1 1 28 0C31 25.4 17 42 17 42Z"/><g class="map-pin__glyph">${pinGlyphs[state] ?? pinGlyphs.Unconfirmed}</g></svg>`;
    }

    function createPinIcon(state, selected, count = 1) {
        const statusClass = pinClassByState[state] ?? "map-pin--unconfirmed";
        const grouped = count > 1 ? `<span class="map-pin__count" aria-hidden="true">${count}</span>` : "";
        return L.divIcon({
            className: `map-pin-wrap ${statusClass}${selected ? " map-pin--selected" : ""}`,
            html: `<span class="map-pin-art">${pinSvg(state)}${grouped}</span>`,
            iconSize: [44, 48],
            iconAnchor: [22, 43]
        });
    }

    document.querySelectorAll(".map-legend__pin[data-state]").forEach((pin) => {
        pin.innerHTML = pinSvg(pin.dataset.state);
    });

    function updatePanelRole() {
        const isPhone = window.matchMedia("(max-width: 991.98px)").matches;
        panel.setAttribute("role", isPhone ? "dialog" : "region");
        if (isPhone) panel.setAttribute("aria-modal", "true");
        else panel.removeAttribute("aria-modal");
    }

    function invalidateMap() {
        requestAnimationFrame(() => map.invalidateSize({ pan: false }));
    }

    function closePanel(returnFocus = true) {
        if (panel.hidden) return;
        panel.hidden = true;
        selectedOfficeId = null;
        selectedPin = null;
        selectedMarker = null;
        markers.eachLayer((marker) => marker.setIcon(createPinIcon(marker._mapPinState, false, marker._mapPinCount)));
        invalidateMap();
        if (returnFocus) mapContainer.focus();
    }

    panelClose.addEventListener("click", () => closePanel());
    document.addEventListener("keydown", (event) => {
        if (event.key === "Escape" && !panel.hidden) closePanel();
    });
    window.addEventListener("resize", () => {
        updatePanelRole();
        invalidateMap();
    });
    updatePanelRole();

    function renderFallback(pin) {
        const list = document.createElement("ul");
        list.className = "map-panel__fallback";
        (Array.isArray(pin.windows) ? pin.windows : []).forEach((windowInfo) => {
            const item = document.createElement("li");
            const title = document.createElement("strong");
            title.textContent = windowInfo.name || "Window";
            item.appendChild(title);
            const meta = [windowInfo.label || windowInfo.displayState, windowInfo.age].filter(Boolean).join(" · ");
            if (meta) {
                const detail = document.createElement("span");
                detail.textContent = meta;
                item.appendChild(detail);
            }
            list.appendChild(item);
        });
        panelCards.replaceChildren(list);
    }

    async function loadOfficeCards(pin) {
        const officeId = pin.officeId;
        const requestId = ++cardsRequestId;
        try {
            const response = await fetch(`/Board/Office/${encodeURIComponent(officeId)}`, { credentials: "same-origin" });
            if (!response.ok) throw new Error(`Board request failed: ${response.status}`);
            const html = await response.text();
            if (selectedOfficeId !== officeId || requestId !== cardsRequestId) return;
            const template = document.createElement("template");
            template.innerHTML = html;
            panelCards.replaceChildren(template.content);
        } catch (error) {
            if (selectedOfficeId !== officeId || requestId !== cardsRequestId) return;
            console.warn("Could not load office board cards:", error);
            renderFallback(pin);
        }
    }

    function renderPanel(pin, group, fetchCards) {
        selectedPin = pin;
        panelHeading.textContent = pin.name || "Office";
        const first = group.offices[0];
        const building = typeof first.building === "string" && first.building.trim() &&
            group.offices.every((office) => office.building === first.building) ? first.building : "";
        panelBuilding.textContent = building;
        panelBuilding.hidden = !building;
        panelBoardLink.href = `/?q=${encodeURIComponent(pin.name || "")}`;
        panelChips.replaceChildren();
        const hasMultiple = group.offices.length > 1;
        panelChips.hidden = !hasMultiple;
        if (hasMultiple) {
            group.offices.forEach((office) => {
                const chip = document.createElement("button");
                chip.type = "button";
                chip.className = "map-panel__chip";
                chip.setAttribute("aria-pressed", String(office.officeId === pin.officeId));
                const dot = document.createElement("span");
                dot.className = `map-panel__chip-dot ${pinClassByState[office.worstState] ?? "map-pin--unconfirmed"}`;
                dot.setAttribute("aria-hidden", "true");
                const name = document.createElement("span");
                name.textContent = office.name || "Office";
                chip.append(dot, name);
                chip.addEventListener("click", () => {
                    selectedOfficeId = office.officeId;
                    if (selectedMarker) selectedMarker.setIcon(createPinIcon(selectedMarker._mapPinState, true, selectedMarker._mapPinCount));
                    renderPanel(office, group, true);
                });
                panelChips.appendChild(chip);
            });
        }
        if (fetchCards) {
            const cardsExist = panelCards.childNodes.length > 0;
            if (!cardsExist) panelCards.textContent = "Loading office windows…";
            loadOfficeCards(pin);
        }
    }

    function selectOffice(pin, group, marker) {
        selectedOfficeId = pin.officeId;
        selectedMarker = marker;
        selectedMarker.setIcon(createPinIcon(marker._mapPinState, true, marker._mapPinCount));
        panel.hidden = false;
        renderPanel(pin, group, true);
        invalidateMap();
        panelHeading.focus();
    }

    function updateSuspensionBanner(pins) {
        if (!bannerEl) return;
        const activePin = Array.isArray(pins) ? pins.find((pin) => pin && pin.suspension != null) : null;
        const suspension = activePin ? activePin.suspension : null;
        if (!suspension) {
            bannerEl.replaceChildren();
            bannerEl.hidden = true;
            return;
        }
        const fragment = document.createDocumentFragment();
        const heading = document.createElement("strong");
        heading.textContent = `Official suspension${suspension.type ? ` · ${suspension.type}` : ""}`;
        fragment.appendChild(heading);
        if (typeof suspension.title === "string" && suspension.title.trim()) {
            const title = document.createElement("div");
            title.textContent = suspension.title;
            fragment.appendChild(title);
        }
        if (typeof suspension.age === "string" && suspension.age.trim()) {
            const age = document.createElement("small");
            age.textContent = suspension.age;
            fragment.appendChild(age);
        }
        if (typeof suspension.sourceUrl === "string" && /^https?:\/\//.test(suspension.sourceUrl)) {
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
        if (!Array.isArray(pins)) return;
        updateSuspensionBanner(pins);
        const groups = new Map();
        pins.forEach((pin) => {
            if (typeof pin.lat !== "number" || typeof pin.lng !== "number" || pin.officeId == null) return;
            const key = `${pin.lat},${pin.lng}`;
            let group = groups.get(key);
            if (!group) {
                group = { lat: pin.lat, lng: pin.lng, offices: [], state: "Unconfirmed" };
                groups.set(key, group);
            }
            group.offices.push(pin);
            if ((statePriority[pin.worstState] ?? statePriority.Unconfirmed) < statePriority[group.state]) group.state = pin.worstState;
        });

        let activeGroup = null;
        let activePin = null;
        markers.clearLayers();
        groups.forEach((group) => {
            const officeCount = group.offices.length;
            const officeNames = group.offices.map((pin) => pin.name).filter(Boolean).join(", ") || "Campus office";
            const accessibleName = officeCount > 1 ? `${officeNames} (${officeCount} offices)` : officeNames;
            const marker = L.marker([group.lat, group.lng], {
                icon: createPinIcon(group.state, group.offices.some((pin) => pin.officeId === selectedOfficeId), officeCount),
                title: accessibleName,
                alt: accessibleName
            }).addTo(markers);
            marker._mapPinState = group.state;
            marker._mapPinCount = officeCount;
            if (group.offices.some((pin) => pin.officeId === selectedOfficeId)) {
                activeGroup = group;
                activePin = group.offices.find((pin) => pin.officeId === selectedOfficeId);
                selectedMarker = marker;
            }
            marker.on("click", () => selectOffice(group.offices[0], group, marker));
        });
        if (selectedOfficeId != null) {
            if (!activePin) {
                closePanel(false);
            } else {
                selectedPin = activePin;
                renderPanel(activePin, activeGroup, true);
            }
        }
    }

    function setBackstop(connected) {
        clearInterval(backstopTimer);
        backstopTimer = setInterval(fetchPins, connected ? 300000 : 60000);
    }

    async function fetchPins() {
        if (inFlight) { pending = true; return; }
        inFlight = true;
        try {
            const response = await fetch(pinsUrl, { cache: "no-store" });
            if (!response.ok) {
                console.warn("Failed to fetch pins:", response.status, response.statusText);
                return;
            }
            renderPins(await response.json());
        } catch (error) {
            console.warn("Network error while fetching pins:", error);
        } finally {
            inFlight = false;
            if (pending) { pending = false; fetchPins(); }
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
    connection.onreconnected(() => { setBackstop(true); fetchPins(); });
    let connectedOnce = false;
    function start() {
        connection.start().then(() => {
            setBackstop(true);
            if (connectedOnce) fetchPins();
            connectedOnce = true;
        }).catch(() => setTimeout(start, 10000));
    }
    connection.onclose(() => { setBackstop(false); setTimeout(start, 10000); });
    start();
});
