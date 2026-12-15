// Campus map: MapLibre 3D buildings, office panel, suspension banner, and live refresh.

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
    const fallbackMessage = document.getElementById("map-fallback-message");
    const viewToggle = document.getElementById("map-view-toggle");
    if (!mapContainer || !panel || !panelHeading) return;
    const panelBackLabel = panelBack.querySelector(".map-panel__back-label");
    const boardLinkChevron = panelBoardLink.querySelector("svg");

    const pinsUrl = mapContainer.dataset.pinsUrl;
    if (!pinsUrl) {
        console.error("Missing data-pins-url on #campus-map.");
        return;
    }

    const [south, west, north, east] = mapContainer.dataset.bounds.split(",").map(Number);
    // Portrait phones zoom out to ~z15 to fit the campus width, so the view is ~2 km tall:
    // maxBounds must leave that room or MapLibre keeps the camera zoomed in.
    const latPad = (north - south) * 2.5;
    const lngPad = (east - west) * 1;
    const maxBounds = [[west - lngPad, south - latPad], [east + lngPad, north + latPad]];
    const center = [(west + east) / 2, (south + north) / 2];
    const pinClassByState = {
        Open: "map-pin--open", Limited: "map-pin--limited", Closed: "map-pin--closed",
        Unconfirmed: "map-pin--unconfirmed", Suspended: "map-pin--suspended"
    };
    const statePriority = { Suspended: 0, Open: 1, Limited: 2, Closed: 3, Unconfirmed: 4 };
    const dictionaries = {
        en: {
            webglFallback: "The interactive map is unavailable in this browser. Use the office finder and selected-office panel below.",
            view2d: "2D", view3d: "3D", campusOffice: "Campus office", window: "Window",
            suspended: "Suspended", noActiveWindows: "No active windows",
            windowCountNone: "{0} {1} · none serving now", windowCountServing: "{0} {1} · {2} serving now",
            windowPlural: "windows", windowSingular: "window", officesHere: "{0} offices here",
            thisLocation: "This location", office: "Office", allOfficesHere: "Back to all {0} offices here",
            loadingWindows: "Loading office windows…", noPin: "{0} has no map pin yet{1}.",
            notAvailable: "This office is not available on the map.", officialSuspension: "Official suspension",
            viewAnnouncement: "View official announcement", officesCount: "{0} offices", dismiss: "Dismiss"
        },
        fil: {
            webglFallback: "Hindi available ang interactive na mapa sa browser na ito. Gamitin ang paghahanap ng opisina at panel ng napiling opisina sa ibaba.",
            view2d: "2D", view3d: "3D", campusOffice: "Opisina sa campus", window: "Window",
            suspended: "Suspendido", noActiveWindows: "Walang aktibong window",
            windowCountNone: "{0} {1} · walang nagse-serve ngayon", windowCountServing: "{0} {1} · {2} ang nagse-serve ngayon",
            windowPlural: "mga window", windowSingular: "window", officesHere: "{0} opisina rito",
            thisLocation: "Lokasyong ito", office: "Opisina", allOfficesHere: "Bumalik sa lahat ng {0} opisina rito",
            loadingWindows: "Naglo-load ng mga window ng opisina…", noPin: "Wala pang map pin ang {0}{1}.",
            notAvailable: "Hindi available sa mapa ang opisina na ito.", officialSuspension: "Opisyal na suspensyon",
            viewAnnouncement: "Tingnan ang opisyal na anunsyo", officesCount: "{0} opisina", dismiss: "Isara"
        }
    };
    const t = (key, ...values) => {
        const language = document.documentElement.lang === "fil" ? "fil" : "en";
        return values.reduce((text, value, index) => text.replaceAll(`{${index}}`, value), dictionaries[language][key] || dictionaries.en[key]);
    };
    const reducedMotion = () => window.matchMedia("(prefers-reduced-motion: reduce)").matches;
    let map = null;
    let mapFailed = false;
    let isThreeDimensional = true;

    function showMapFallback() {
        if (mapFailed) return;
        mapFailed = true;
        if (map) {
            map.remove();
            map = null;
        }
        mapContainer.hidden = true;
        viewToggle.hidden = true;
        fallbackMessage.textContent = t("webglFallback");
        fallbackMessage.hidden = false;
    }

    if (!window.maplibregl || window.maplibregl.supported?.() === false) {
        showMapFallback();
    } else {
        try {
            // CSP build: the worker loads from our origin instead of a blob: URL.
            maplibregl.setWorkerUrl(mapContainer.dataset.workerUrl);
            map = new maplibregl.Map({
                container: mapContainer,
                style: "https://tiles.openfreemap.org/styles/liberty",
                center,
                zoom: 17,
                pitch: 58,
                bearing: -20,
                maxBounds,
                maxZoom: 20,
                attributionControl: false,
                dragRotate: true,
                pitchWithRotate: true,
                touchPitch: true
            });
            map.addControl(new maplibregl.NavigationControl({ visualizePitch: true }), "top-right");
            map.addControl(new maplibregl.AttributionControl({ compact: true }), "bottom-right");
            map.once("error", () => showMapFallback());
            map.on("style.load", () => {
                const buildings = map.getLayer("building-3d");
                if (buildings) {
                    map.setPaintProperty("building-3d", "fill-extrusion-color", "#c9b9a7");
                    map.setPaintProperty("building-3d", "fill-extrusion-opacity", 0.85);
                    map.setLayoutProperty("building-3d", "visibility", isThreeDimensional ? "visible" : "none");
                }
            });
        } catch (error) {
            console.warn("Could not initialize campus map:", error);
            showMapFallback();
        }
    }
    viewToggle.textContent = t("view2d");
    viewToggle.setAttribute("aria-pressed", "true");
    viewToggle.addEventListener("click", () => {
        if (!map || mapFailed) return;
        const threeDimensional = viewToggle.getAttribute("aria-pressed") === "true";
        const pitch = threeDimensional ? 0 : 58;
        isThreeDimensional = !threeDimensional;
        viewToggle.setAttribute("aria-pressed", String(isThreeDimensional));
        viewToggle.textContent = threeDimensional ? t("view3d") : t("view2d");
        const visibility = threeDimensional ? "none" : "visible";
        if (map.getLayer("building-3d")) map.setLayoutProperty("building-3d", "visibility", visibility);
        if (reducedMotion()) map.jumpTo({ pitch });
        else map.easeTo({ pitch, duration: 600 });
    });

    const bannerEl = document.getElementById("map-suspension-banner");
    let mapMarkers = new Set();
    let initialCameraFitted = false;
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

    function createPinElement(state, selected, count = 1, title = t("campusOffice")) {
        const statusClass = pinClassByState[state] ?? "map-pin--unconfirmed";
        const grouped = count > 1 ? `<span class="map-pin__count" aria-hidden="true">${count}</span>` : "";
        const element = document.createElement("button");
        element.type = "button";
        element.className = `map-pin-wrap ${statusClass}${selected ? " map-pin--selected is-selected" : ""}`;
        element.setAttribute("aria-label", title);
        element.title = title;
        element.innerHTML = `<span class="map-pin-art">${pinSvg(state)}${grouped}</span>`;
        return element;
    }

    function setMarkerSelected(marker, selected) {
        marker.element.classList.toggle("map-pin--selected", selected);
        marker.element.classList.toggle("is-selected", selected);
    }

    function clearMarkerSelection() {
        mapMarkers.forEach((marker) => setMarkerSelected(marker, false));
    }

    function updatePanelRole() {
        const isPhone = window.matchMedia("(max-width: 991.98px)").matches;
        panel.setAttribute("role", isPhone ? "dialog" : "region");
        if (isPhone) panel.setAttribute("aria-modal", "true");
        else panel.removeAttribute("aria-modal");
    }

    function invalidateMap() {
        if (map && !mapFailed) requestAnimationFrame(() => map.resize());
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
        window.iskoHoursToast?.hide();
        selectedGroupKey = null;
        selectedOfficeId = null;
        selectedMarker = null;
        clearMarkerSelection();
        invalidateMap();
        if (returnFocus && !mapFailed) mapContainer.focus();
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
            title.textContent = windowInfo.name || t("window");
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
        if (office.worstState === "Suspended") return t("suspended");
        const windows = Array.isArray(office.windows) ? office.windows : [];
        if (windows.length === 0) return t("noActiveWindows");
        const open = windows.filter((w) => w.displayState === "Open" || w.displayState === "Limited").length;
        const noun = windows.length === 1 ? t("windowSingular") : t("windowPlural");
        return open === 0 ? t("windowCountNone", windows.length, noun) : t("windowCountServing", windows.length, noun, open);
    }

    function renderBuilding(group, focusOfficeId = null) {
        const building = sharedBuilding(group);
        panelBuilding.textContent = t("officesHere", group.offices.length);
        panelBuilding.hidden = false;
        panelHeading.textContent = building || t("thisLocation");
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
            name.textContent = office.name || t("office");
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
        panelHeading.textContent = pin.name || t("office");
        if (officeSearch) officeSearch.value = String(pin.officeId);
        if (officeSearchStatus) officeSearchStatus.textContent = "";
        panelOffices.hidden = true;
        panelOffices.replaceChildren();
        panelBack.hidden = !multiple;
        panelBackLabel.textContent = multiple ? t("allOfficesHere", group.offices.length) : "";
        panelBoardLink.hidden = false;
        panelBoardLink.href = `/?q=${encodeURIComponent(pin.name || "")}`;
        panelCards.hidden = false;
        if (fetchCards) {
            if (panelCards.childNodes.length === 0) panelCards.textContent = t("loadingWindows");
            loadOfficeCards(pin);
        }
    }

    function showOfficeHours(pin) {
        window.iskoHoursToast?.show({ key: `map-${pin.officeId}`, office: pin.name, hours: pin.hours, openDays: pin.openDays });
    }

    function openOffice(office, group) {
        selectedOfficeId = office.officeId;
        panelCards.replaceChildren();
        renderOffice(office, group, true);
        showOfficeHours(office);
        panel.scrollTop = 0;
        focusPanelHeading();
    }

    let currentGroup = null;
    panelBack.addEventListener("click", () => {
        if (!currentGroup) return;
        const previous = selectedOfficeId;
        window.iskoHoursToast?.hide(`map-${previous}`);
        selectedOfficeId = null;
        cardsRequestId++;
        panel.scrollTop = 0;
        const row = renderBuilding(currentGroup, previous);
        (row ?? panelHeading).focus();
    });

    function selectGroup(group, marker) {
        if (selectedMarker && selectedMarker !== marker) setMarkerSelected(selectedMarker, false);
        selectedGroupKey = group.key;
        selectedMarker = marker;
        currentGroup = group;
        if (marker) setMarkerSelected(marker, true);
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
            showOfficeHours(group.offices[0]);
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
        clearMarkerSelection();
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
        message.textContent = t("noPin", officeName, building ? ` · ${building}` : "");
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
        const title = typeof suspension.title === "string" ? suspension.title.trim() : "";
        const iconWrap = document.createElement("span");
        iconWrap.className = "ic-toast-icon";
        iconWrap.appendChild(spriteIcon("alert-triangle"));
        const body = document.createElement("div");
        body.className = "ic-toast-body";
        const heading = document.createElement("p");
        heading.className = "ic-toast-eyebrow";
        heading.textContent = `${t("officialSuspension")}${suspension.source ? ` · ${suspension.source}` : ""}`;
        body.appendChild(heading);
        if (title) {
            const titleEl = document.createElement("p");
            titleEl.className = "ic-toast-title";
            titleEl.textContent = title;
            body.appendChild(titleEl);
        }
        const meta = document.createElement("p");
        meta.className = "ic-toast-meta";
        if (typeof suspension.age === "string" && suspension.age.trim()) meta.append(suspension.age);
        if (typeof suspension.sourceUrl === "string" && /^https:\/\//.test(suspension.sourceUrl)) {
            if (meta.childNodes.length) meta.append(" · ");
            const link = document.createElement("a");
            link.href = suspension.sourceUrl;
            link.rel = "noopener noreferrer";
            link.target = "_blank";
            link.textContent = t("viewAnnouncement");
            meta.appendChild(link);
        }
        if (meta.childNodes.length) body.appendChild(meta);
        const close = document.createElement("button");
        close.type = "button";
        close.className = "ic-toast-close";
        close.dataset.toastDismiss = "";
        close.setAttribute("aria-label", t("dismiss"));
        close.appendChild(spriteIcon("close"));
        bannerEl.dataset.toastKey = typeof suspension.key === "string" && suspension.key ? suspension.key : title;
        bannerEl.replaceChildren(iconWrap, body, close);
        bannerEl.hidden = false;
        window.iskoApplyToasts?.();
    }

    function spriteIcon(name) {
        const ns = "http://www.w3.org/2000/svg";
        const svg = document.createElementNS(ns, "svg");
        svg.setAttribute("class", "ic-icon");
        svg.setAttribute("data-icon", name);
        svg.setAttribute("viewBox", "0 0 24 24");
        svg.setAttribute("aria-hidden", "true");
        svg.setAttribute("focusable", "false");
        svg.setAttribute("fill", "currentColor");
        const face = document.createElementNS(ns, "g");
        face.setAttribute("class", "ic-face");
        const use = document.createElementNS(ns, "use");
        use.setAttribute("href", `#ic-${name}`);
        face.appendChild(use);
        svg.appendChild(face);
        return svg;
    }

    function fitInitialCamera(groups) {
        if (initialCameraFitted || !map || mapFailed) return;
        const isPhone = window.matchMedia("(max-width: 991.98px)").matches;
        // Frame the office pins; CampusBounds is a generous validation box that reaches over the river.
        const points = groups.size
            ? [...groups.values()]
            : [{ lng: west, lat: south }, { lng: east, lat: north }];
        let fitWest = Infinity;
        let fitSouth = Infinity;
        let fitEast = -Infinity;
        let fitNorth = -Infinity;
        points.forEach((group) => {
            fitWest = Math.min(fitWest, group.lng);
            fitSouth = Math.min(fitSouth, group.lat);
            fitEast = Math.max(fitEast, group.lng);
            fitNorth = Math.max(fitNorth, group.lat);
        });
        const { width, height } = map.getContainer().getBoundingClientRect();
        const markerPadding = 28;
        const edgePadding = isPhone
            ? Math.min(markerPadding * 2, Math.max(0, Math.floor((Math.min(width, height) - 1) / 4)))
            : 48;
        map.fitBounds([[fitWest, fitSouth], [fitEast, fitNorth]], {
            padding: edgePadding,
            pitch: isPhone ? 45 : 55,
            bearing: -20,
            maxZoom: 17.5,
            duration: reducedMotion() ? 0 : 600
        });
        initialCameraFitted = true;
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
        mapMarkers.forEach((marker) => marker.remove());
        mapMarkers.clear();
        groups.forEach((group) => {
            group.offices.forEach((office) => officeGroups.set(Number(office.officeId), group));
            const officeCount = group.offices.length;
            const officeNames = group.offices.map((pin) => pin.name).filter(Boolean).join(", ") || t("campusOffice");
            const accessibleName = officeCount > 1 ? `${officeNames} (${t("officesCount", officeCount)})` : officeNames;
            if (!map || mapFailed) {
                if (group.key === selectedGroupKey) activeGroup = group;
                return;
            }
            const element = createPinElement(group.state, group.key === selectedGroupKey, officeCount, accessibleName);
            const marker = new maplibregl.Marker({ element, anchor: "bottom" }).setLngLat([group.lng, group.lat]).addTo(map);
            const markerHandle = {
                element,
                remove: () => marker.remove()
            };
            group.offices.forEach((office) => officeMarkers.set(Number(office.officeId), markerHandle));
            mapMarkers.add(markerHandle);
            if (group.key === selectedGroupKey) {
                activeGroup = group;
                selectedMarker = markerHandle;
            }
            element.addEventListener("click", () => selectGroup(group, markerHandle));
            element.addEventListener("keydown", (event) => {
                if (event.key === "Enter" && !event.repeat) {
                    event.preventDefault();
                    selectGroup(group, markerHandle);
                }
            });
        });

        const requestedOfficeId = Number(mapContainer.dataset.officeId);
        if (selectedGroupKey == null && requestedOfficeId && officeSearch && !mapContainer.dataset.requestedOfficeHandled) {
            mapContainer.dataset.requestedOfficeHandled = "true";
            officeSearch.value = String(requestedOfficeId);
            const option = officeSearch.selectedOptions[0];
            if (!option || option.value !== String(requestedOfficeId)) {
                if (officeSearchStatus) officeSearchStatus.textContent = t("notAvailable");
            } else {
                selectSearchedOffice(option, false);
            }
            fitInitialCamera(groups);
            return;
        }
        if (selectedGroupKey == null) {
            fitInitialCamera(groups);
            return;
        }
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

    function selectSearchedOffice(option, moveCamera = true) {
        if (!option || !option.value) return;
        const officeId = Number(option.value);
        const group = officeGroups.get(officeId);
        const marker = officeMarkers.get(officeId);
        if (!group) {
            showUnpinnedOffice(option);
            return;
        }
        if (moveCamera && map && !mapFailed) {
            const target = { center: [group.lng, group.lat], zoom: Math.max(map.getZoom(), 17), pitch: map.getPitch() };
            if (reducedMotion()) map.jumpTo(target);
            else map.flyTo(target);
        }
        selectGroup(group, marker || null);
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
