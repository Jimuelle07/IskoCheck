// Admin office pin: keep the draggable Leaflet marker and coordinate inputs in sync.

document.addEventListener("DOMContentLoaded", () => {
    const mapContainer = document.getElementById("admin-pin-map");
    if (!mapContainer) {
        return;
    }

    const latitude = document.getElementById("Latitude");
    const longitude = document.getElementById("Longitude");
    const [south, west, north, east] = mapContainer.dataset.bounds.split(",").map(Number);
    const bounds = L.latLngBounds([south, west], [north, east]);
    const initialLat = mapContainer.dataset.lat?.trim();
    const initialLng = mapContainer.dataset.lng?.trim();
    const hasInitialPosition = initialLat && initialLng &&
        Number.isFinite(Number(initialLat)) && Number.isFinite(Number(initialLng));
    const officePosition = hasInitialPosition
        ? L.latLng(Number(initialLat), Number(initialLng))
        : bounds.getCenter();
    let position = bounds.contains(officePosition) ? officePosition : bounds.getCenter();
    const map = L.map(mapContainer, { maxBounds: bounds.pad(0.1), maxBoundsViscosity: 1.0, maxZoom: 19, zoomControl: false });
    L.control.zoom({
        zoomInText: document.getElementById("map-zoom-in").innerHTML,
        zoomOutText: document.getElementById("map-zoom-out").innerHTML,
        zoomInTitle: mapContainer.dataset.zoomInTitle,
        zoomOutTitle: mapContainer.dataset.zoomOutTitle
    }).addTo(map);
    map.fitBounds(bounds);
    map.setMinZoom(map.getBoundsZoom(bounds));
    map.on("resize", () => map.setMinZoom(map.getBoundsZoom(bounds)));
    map.panTo(position);

    L.tileLayer("https://tile.openstreetmap.org/{z}/{x}/{y}.png", {
        attribution: `© <a href="https://www.openstreetmap.org/copyright">${mapContainer.dataset.attribution}</a>`,
        maxZoom: 19,
    }).addTo(map);

    const markerIcon = L.divIcon({
        className: "map-pin-wrap map-pin--placement",
        html: `<span class="map-pin-art">${document.getElementById("admin-pin-marker").innerHTML}</span>`,
        iconSize: [44, 48],
        iconAnchor: [22, 43]
    });
    const marker = L.marker(position, { draggable: true, icon: markerIcon, title: mapContainer.dataset.markerTitle }).addTo(map);
    function syncInputs() {
        latitude.value = position.lat.toFixed(6);
        longitude.value = position.lng.toFixed(6);
    }
    function placeMarker(point) {
        if (bounds.contains(point)) {
            position = point;
        }
        marker.setLatLng(position);
        syncInputs();
        latitude.dispatchEvent(new Event("change", { bubbles: true }));
        longitude.dispatchEvent(new Event("change", { bubbles: true }));
    }
    syncInputs();
    marker.on("dragend", () => placeMarker(marker.getLatLng()));
    map.on("click", event => placeMarker(event.latlng));

    const moveMarker = () => {
        const lat = latitude.valueAsNumber;
        const lng = longitude.valueAsNumber;
        if (!Number.isFinite(lat) || !Number.isFinite(lng) || !bounds.contains([lat, lng])) {
            return;
        }

        position = L.latLng(lat, lng);
        marker.setLatLng(position);
        map.panTo(position);
    };

    latitude.addEventListener("change", moveMarker);
    longitude.addEventListener("change", moveMarker);
});
