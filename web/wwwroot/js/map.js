// Campus map: Leaflet pins, office panel, suspension banner, and live refresh.

document.addEventListener("DOMContentLoaded", () => {
    const mapContainer = document.getElementById("campus-map");
    const panel = document.getElementById("map-office-panel");
    const panelHeading = document.getElementById("map-panel-heading");
    const panelBuilding = document.getElementById("map-panel-building");
    const panelBack = document.getElementById("map-panel-back");
    const panelOffices = document.getElementById("map-panel-offices");
    const panelBoardLink = document.getElementById("map-panel-board-link");
    const panelCards = document.getElementById("map-panel-cards");
    const panelClose = document.getElementById("map-panel-close");
    const officeSearch = document.getElementById("map-office-search");
    const officeSearchStatus = document.getElementById("map-office-search-status");
    if (!mapContainer || !panel || !panelHeading) return;
    const panelBackLabel = panelBack.querySelector(".map-panel__back-label");
    const boardLinkChevron = panelBoardLink.querySelector("svg");

    const pinsUrl = mapContainer.dataset.pinsUrl;
    if (!pinsUrl) {
        console.error("Missing data-pins-url on #campus-map.");
        return;
    }

    const bannerEl = document.getElementById("map-suspension-banner");
    const [south, west, north, east] = mapContainer.dataset.bounds.split(",").map(Number);
    const bounds = L.latLngBounds([south, west], [north, east]);
    const map = L.map(mapContainer, { maxBoundsViscosity: 1.0, maxZoom: 19, zoomControl: false });
    L.control.zoom({
        zoomInText: document.getElementById("map-zoom-in").innerHTML,
        zoomOutText: document.getElementById("map-zoom-out").innerHTML
    }).addTo(map);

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
        attribution: '© <a href="https://www.openstreetmap.org/copyright">OpenStreetMap contributors</a>',
        maxZoom: 19
    }).addTo(map);

    const pinClassByState = {
        Open: "map-pin--open", Limited: "map-pin--limited", Closed: "map-pin--closed",
        Unconfirmed: "map-pin--unconfirmed", Suspended: "map-pin--suspended"
    };
    const statePriority = { Suspended: 0, Open: 1, Limited: 2, Closed: 3, Unconfirmed: 4 };
    const markers = L.layerGroup().addTo(map);
    // Panel shows either a building (every office at one pin) or one office's window cards.
    let selectedGroupKey = null;
    let selectedOfficeId = null;
    let selectedMarker = null;
    let officeGroups = new Map();
    let officeMarkers = new Map();
    let cardsRequestId = 0;
    let debounceTimer = null;
    let inFlight = false;
    let pending = false;
    let backstopTimer = null;

    // Marker art is the server-rendered legend pins (_MapPin), one trusted SVG per state.
    const pinMarkup = Object.create(null);
    document.querySelectorAll(".map-legend__pin[data-state] > svg.map-pin__svg").forEach((svg) => {
        pinMarkup[svg.parentElement.dataset.state] = svg.outerHTML;
    });

    function pinSvg(state) {
        return pinMarkup[state] ?? pinMarkup.Unconfirmed;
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

    function updatePanelRole() {
        const isPhone = window.matchMedia("(max-width: 991.98px)").matches;
        panel.setAttribute("role", isPhone ? "dialog" : "region");
        if (isPhone) panel.setAttribute("aria-modal", "true");
        else panel.removeAttribute("aria-modal");
    }

    function invalidateMap() {
        requestAnimationFrame(() => map.invalidateSize({ pan: false }));
    }
    function focusPanelHeading() {
        panelHeading.focus();
        if (window.matchMedia("(max-width: 991.98px)").matches) {
            const reducedMotion = window.matchMedia("(prefers-reduced-motion: reduce)").matches;
            panel.scrollIntoView({ block: "nearest", behavior: reducedMotion ? "auto" : "smooth" });
        }
    }


    function closePanel(returnFocus = true) {
        if (panel.hidden) return;
        panel.hidden = true;
        selectedGroupKey = null;
        selectedOfficeId = null;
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

    function sharedBuilding(group) {
        const first = group.offices[0].building;
        return typeof first === "string" && first.trim() &&
            group.offices.every((office) => office.building === first) ? first : "";
    }

    function officeSummary(office) {
        if (office.worstState === "Suspended") return "Suspended";
        const windows = Array.isArray(office.windows) ? office.windows : [];
        if (windows.length === 0) return "No active windows";
        const open = windows.filter((w) => w.displayState === "Open" || w.displayState === "Limited").length;
        const noun = windows.length === 1 ? "window" : "windows";
        return open === 0 ? `${windows.length} ${noun} · none serving now` : `${windows.length} ${noun} · ${open} serving now`;
    }

    function renderBuilding(group, focusOfficeId = null) {
        const building = sharedBuilding(group);
        panelBuilding.textContent = `${group.offices.length} offices here`;
        panelBuilding.hidden = false;
        panelHeading.textContent = building || "This location";
        panelBack.hidden = true;
        panelBoardLink.hidden = true;
        panelCards.hidden = true;
        panelCards.replaceChildren();
        const sorted = [...group.offices].sort((a, b) =>
            (statePriority[a.worstState] ?? 9) - (statePriority[b.worstState] ?? 9) || (a.name || "").localeCompare(b.name || ""));
        let focusTarget = null;
        panelOffices.replaceChildren(...sorted.map((office) => {
            const item = document.createElement("li");
            const row = document.createElement("button");
            row.type = "button";
            row.className = "map-panel__office";
            const pin = document.createElement("span");
            pin.className = `map-legend__pin ${pinClassByState[office.worstState] ?? "map-pin--unconfirmed"}`;
            pin.setAttribute("aria-hidden", "true");
            pin.innerHTML = pinSvg(office.worstState);
            const text = document.createElement("span");
            text.className = "map-panel__office-text";
            const name = document.createElement("span");
            name.className = "map-panel__office-name";
            name.textContent = office.name || "Office";
            const meta = document.createElement("span");
            meta.className = "map-panel__office-meta";
            meta.textContent = officeSummary(office);
            text.append(name, meta);
            const chevron = document.createElement("span");
            chevron.className = "map-panel__office-chevron";
            chevron.setAttribute("aria-hidden", "true");
            chevron.appendChild(boardLinkChevron.cloneNode(true));
            row.append(pin, text, chevron);
            row.dataset.officeId = String(office.officeId);
            row.addEventListener("click", () => openOffice(office, group));
            item.appendChild(row);
            if (office.officeId === focusOfficeId) focusTarget = row;
            return item;
        }));
        panelOffices.hidden = false;
        return focusTarget;
    }

    function renderOffice(pin, group, fetchCards) {
        const multiple = group.offices.length > 1;
        const building = sharedBuilding(group) || (typeof pin.building === "string" ? pin.building : "");
        panelBuilding.textContent = building;
        panelBuilding.hidden = !building;
        panelHeading.textContent = pin.name || "Office";
        if (officeSearch) officeSearch.value = String(pin.officeId);
        if (officeSearchStatus) officeSearchStatus.textContent = "";
        panelOffices.hidden = true;
        panelOffices.replaceChildren();
        panelBack.hidden = !multiple;
        panelBackLabel.textContent = multiple ? `All ${group.offices.length} offices here` : "";
        panelBoardLink.hidden = false;
        panelBoardLink.href = `/?q=${encodeURIComponent(pin.name || "")}`;
        panelCards.hidden = false;
        if (fetchCards) {
            if (panelCards.childNodes.length === 0) panelCards.textContent = "Loading office windows…";
            loadOfficeCards(pin);
        }
    }

    function openOffice(office, group) {
        selectedOfficeId = office.officeId;
        panelCards.replaceChildren();
        renderOffice(office, group, true);
        panel.scrollTop = 0;
        focusPanelHeading();
    }

    let currentGroup = null;
    panelBack.addEventListener("click", () => {
        if (!currentGroup) return;
        const previous = selectedOfficeId;
        selectedOfficeId = null;
        cardsRequestId++;
        panel.scrollTop = 0;
        const row = renderBuilding(currentGroup, previous);
        (row ?? panelHeading).focus();
    });

    function selectGroup(group, marker) {
        if (selectedMarker && selectedMarker !== marker)
            selectedMarker.setIcon(createPinIcon(selectedMarker._mapPinState, false, selectedMarker._mapPinCount));
        selectedGroupKey = group.key;
        selectedMarker = marker;
        currentGroup = group;
        marker.setIcon(createPinIcon(marker._mapPinState, true, marker._mapPinCount));
        panel.hidden = false;
        panel.scrollTop = 0;
        panelCards.replaceChildren();
        if (officeSearch) officeSearch.value = "";
        if (officeSearchStatus) officeSearchStatus.textContent = "";
        if (group.offices.length > 1) {
            selectedOfficeId = null;
            cardsRequestId++;
            renderBuilding(group);
        } else {
            selectedOfficeId = group.offices[0].officeId;
            renderOffice(group.offices[0], group, true);
        }
        invalidateMap();
        focusPanelHeading();
    }

    function showUnpinnedOffice(option) {
        const officeName = option.textContent.trim();
        const building = option.dataset.building || "";
        selectedGroupKey = null;
        selectedOfficeId = Number(option.value);
        selectedMarker = null;
        currentGroup = null;
        cardsRequestId++;
        markers.eachLayer((marker) => marker.setIcon(createPinIcon(marker._mapPinState, false, marker._mapPinCount)));
        panel.hidden = false;
        panel.scrollTop = 0;
        panelBuilding.textContent = building;
        panelBuilding.hidden = !building;
        panelHeading.textContent = officeName;
        panelBack.hidden = true;
        panelOffices.hidden = true;
        panelOffices.replaceChildren();
        panelCards.hidden = false;
        const message = document.createElement("p");
        message.className = "map-panel__no-pin";
        message.textContent = `${officeName} has no map pin yet${building ? ` · ${building}` : ""}.`;
        panelCards.replaceChildren(message);
        panelBoardLink.hidden = false;
        panelBoardLink.href = `/?q=${encodeURIComponent(officeName)}`;
        if (officeSearchStatus) officeSearchStatus.textContent = message.textContent;
        invalidateMap();
        focusPanelHeading();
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
                group = { key, lat: pin.lat, lng: pin.lng, offices: [], state: "Unconfirmed" };
                groups.set(key, group);
            }
            group.offices.push(pin);
            if ((statePriority[pin.worstState] ?? statePriority.Unconfirmed) < statePriority[group.state]) group.state = pin.worstState;
        });

        let activeGroup = null;
        officeGroups = new Map();
        officeMarkers = new Map();
        markers.clearLayers();
        groups.forEach((group) => {
            group.offices.forEach((office) => officeGroups.set(Number(office.officeId), group));
            const officeCount = group.offices.length;
            const officeNames = group.offices.map((pin) => pin.name).filter(Boolean).join(", ") || "Campus office";
            const accessibleName = officeCount > 1 ? `${officeNames} (${officeCount} offices)` : officeNames;
            const marker = L.marker([group.lat, group.lng], {
                icon: createPinIcon(group.state, group.key === selectedGroupKey, officeCount),
                title: accessibleName,
                alt: accessibleName
            }).addTo(markers);
            marker._mapPinState = group.state;
            marker._mapPinCount = officeCount;
            group.offices.forEach((office) => officeMarkers.set(Number(office.officeId), marker));
            if (group.key === selectedGroupKey) {
                activeGroup = group;
                selectedMarker = marker;
            }
            marker.on("click", () => selectGroup(group, marker));
            marker.getElement().addEventListener("keydown", event => {
                if (event.key === "Enter" && !event.repeat) selectGroup(group, marker);
            });
        });

        const requestedOfficeId = Number(mapContainer.dataset.officeId);
        if (selectedGroupKey == null && requestedOfficeId && officeSearch && !mapContainer.dataset.requestedOfficeHandled) {
            mapContainer.dataset.requestedOfficeHandled = "true";
            officeSearch.value = String(requestedOfficeId);
            const option = officeSearch.selectedOptions[0];
            if (!option || option.value !== String(requestedOfficeId)) {
                if (officeSearchStatus) officeSearchStatus.textContent = "This office is not available on the map.";
            } else {
                selectSearchedOffice(option);
            }
            return;
        }
        if (selectedGroupKey == null) return;
        const activeOffice = activeGroup && selectedOfficeId != null
            ? activeGroup.offices.find((pin) => Number(pin.officeId) === Number(selectedOfficeId)) : null;
        if (!activeGroup || (selectedOfficeId != null && !activeOffice)) {
            closePanel(false);
            return;
        }
        currentGroup = activeGroup;
        if (activeOffice) {
            renderOffice(activeOffice, activeGroup, true);
            return;
        }
        const focusedRow = panelOffices.contains(document.activeElement) ? document.activeElement : null;
        const row = renderBuilding(activeGroup, focusedRow ? Number(focusedRow.dataset.officeId) : null);
        if (focusedRow && row) row.focus();
    }

    function selectSearchedOffice(option) {
        if (!option || !option.value) return;
        const officeId = Number(option.value);
        const group = officeGroups.get(officeId);
        const marker = officeMarkers.get(officeId);
        if (!group || !marker) {
            showUnpinnedOffice(option);
            return;
        }
        map.setView([group.lat, group.lng], Math.max(map.getZoom(), 17), { animate: false });
        selectGroup(group, marker);
        if (group.offices.length > 1) {
            const office = group.offices.find((pin) => Number(pin.officeId) === officeId);
            if (office) openOffice(office, group);
        }
    }

    officeSearch?.addEventListener("change", () => {
        const option = officeSearch.selectedOptions[0];
        if (option?.value) selectSearchedOffice(option);
        else {
            if (officeSearchStatus) officeSearchStatus.textContent = "";
            closePanel(false);
        }
    });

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
