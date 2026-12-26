import { createBackground } from "./background.js";
import { createPainters } from "./painters.js";

const STAR_LAYERS = [
  { count: 70, speed: 0.08, radius: 1.0, alpha: 0.42 },
  { count: 44, speed: 0.16, radius: 1.5, alpha: 0.65 },
  { count: 20, speed: 0.28, radius: 2.1, alpha: 0.85 }
];

function seededRandom(seed) {
  let state = seed >>> 0;
  return () => {
    state = (1664525 * state + 1013904223) >>> 0;
    return state / 4294967296;
  };
}

function lerp(start, end, factor) {
  return start + (end - start) * factor;
}

function lerpAngleDegrees(start, end, factor) {
  const delta = ((end - start + 540) % 360) - 180;
  return (start + delta * factor + 360) % 360;
}

export function createArenaRenderer(canvas, onHudUpdate) {
  const context = canvas.getContext("2d");
  const rng = seededRandom(424242);
  const stars = STAR_LAYERS.flatMap((layer) =>
    Array.from({ length: layer.count }, () => ({
      x: rng(),
      y: rng(),
      speed: layer.speed,
      radius: layer.radius,
      alpha: layer.alpha * (0.6 + rng() * 0.4),
      phase: rng() * Math.PI * 2
    }))
  );

  const camera = {
    zoom: 1,
    offsetX: 0,
    offsetY: 0,
    autoFit: true
  };

  let dragState = null;
  let animationFrameId = null;
  let snapshotTime = performance.now();
  let currentPlayerId = "";
  let currentSnapshot = null;
  const interpolatedItems = new Map();
  const torpedoTrails = new Map();

  const { drawBackground, drawArenaGrid } = createBackground(context, camera, stars);
  const painters = createPainters(context, torpedoTrails, () => currentPlayerId);
  let layers = new Map();

  function resizeCanvas() {
    const rect = canvas.getBoundingClientRect();
    const dpr = window.devicePixelRatio || 1;
    const width = Math.max(1, Math.round(rect.width * dpr));
    const height = Math.max(1, Math.round(rect.height * dpr));
    if (canvas.width !== width || canvas.height !== height) {
      canvas.width = width;
      canvas.height = height;
    }
    return { width: rect.width || 1, height: rect.height || 1, dpr };
  }

  function fitCamera(viewWidth, viewHeight, arenaWidth, arenaHeight) {
    const padding = 44;
    const scaleX = (viewWidth - padding * 2) / Math.max(1, arenaWidth);
    const scaleY = (viewHeight - padding * 2) / Math.max(1, arenaHeight);
    camera.zoom = Math.max(0.25, Math.min(2.2, Math.min(scaleX, scaleY)));
    camera.offsetX = viewWidth / 2 - (arenaWidth / 2) * camera.zoom;
    camera.offsetY = viewHeight / 2 - (arenaHeight / 2) * camera.zoom;
  }

  function updateSnapshot(snapshot, playerId) {
    currentPlayerId = playerId || "";
    const previousSnapshot = currentSnapshot;
    currentSnapshot = snapshot;
    snapshotTime = performance.now();

    if (!snapshot) {
      interpolatedItems.clear();
      torpedoTrails.clear();
      return;
    }

    const activeIds = new Set();
    (snapshot.items || []).forEach(item => {
      activeIds.add(item.itemId);
      const existing = interpolatedItems.get(item.itemId);
      if (existing) {
        existing.fromX = existing.renderX;
        existing.fromY = existing.renderY;
        existing.fromAngle = existing.renderAngle;
        existing.targetX = item.positionX;
        existing.targetY = item.positionY;
        existing.targetAngle = item.angleDegrees;
        existing.data = item;
      } else {
        interpolatedItems.set(item.itemId, {
          fromX: item.positionX,
          fromY: item.positionY,
          fromAngle: item.angleDegrees,
          renderX: item.positionX,
          renderY: item.positionY,
          renderAngle: item.angleDegrees,
          targetX: item.positionX,
          targetY: item.positionY,
          targetAngle: item.angleDegrees,
          data: item
        });
      }

      if (item.type === "Torpedo") {
        const trail = torpedoTrails.get(item.itemId) || [];
        trail.push({ x: item.positionX, y: item.positionY });
        if (trail.length > 9) {
          trail.shift();
        }
        torpedoTrails.set(item.itemId, trail);
      }
    });

    interpolatedItems.forEach((_, key) => {
      if (!activeIds.has(key)) {
        interpolatedItems.delete(key);
        torpedoTrails.delete(key);
      }
    });

    layers = Map.groupBy(interpolatedItems.values(), entry => entry.data.type);
    if (!previousSnapshot || previousSnapshot.matchId !== snapshot.matchId) {
      camera.autoFit = true;
    }

    if (onHudUpdate) {
      onHudUpdate(snapshot);
    }
  }

  function renderFrame(now) {
    const { width, height, dpr } = resizeCanvas();
    const elapsedSec = now / 1000;
    const interpFactor = Math.min(1, (now - snapshotTime) / 95);

    interpolatedItems.forEach(entry => {
      entry.renderX = lerp(entry.fromX, entry.targetX, interpFactor);
      entry.renderY = lerp(entry.fromY, entry.targetY, interpFactor);
      entry.renderAngle = lerpAngleDegrees(entry.fromAngle, entry.targetAngle, interpFactor);
    });

    context.save();
    context.setTransform(dpr, 0, 0, dpr, 0, 0);
    drawBackground(width, height, elapsedSec);

    if (currentSnapshot) {
      const arenaWidth = currentSnapshot.arenaWidth || 1200;
      const arenaHeight = currentSnapshot.arenaHeight || 800;
      if (camera.autoFit) {
        fitCamera(width, height, arenaWidth, arenaHeight);
      }

      context.save();
      context.translate(camera.offsetX, camera.offsetY);
      context.scale(camera.zoom, camera.zoom);

      drawArenaGrid(arenaWidth, arenaHeight);

      painters.forEach((draw, type) => layers.get(type)?.forEach(entry => draw(entry, elapsedSec)));
      context.restore();
    } else {
      context.fillStyle = "rgba(156, 176, 217, 0.72)";
      context.font = "14px system-ui, sans-serif";
      context.textAlign = "center";
      context.fillText("Нет активного матча. Запустите поиск, тренировку с ботом или приватное лобби.", width / 2, height / 2);
    }

    context.restore();
    animationFrameId = requestAnimationFrame(renderFrame);
  }

  function handleWheel(event) {
    event.preventDefault();
    if (!currentSnapshot) {
      return;
    }
    const rect = canvas.getBoundingClientRect();
    const pointerX = event.clientX - rect.left;
    const pointerY = event.clientY - rect.top;
    const worldX = (pointerX - camera.offsetX) / camera.zoom;
    const worldY = (pointerY - camera.offsetY) / camera.zoom;
    const factor = event.deltaY < 0 ? 1.12 : 0.89;
    camera.zoom = Math.max(0.25, Math.min(3.2, camera.zoom * factor));
    camera.offsetX = pointerX - worldX * camera.zoom;
    camera.offsetY = pointerY - worldY * camera.zoom;
    camera.autoFit = false;
  }

  function handlePointerDown(event) {
    dragState = {
      x: event.clientX,
      y: event.clientY,
      startOffsetX: camera.offsetX,
      startOffsetY: camera.offsetY
    };
    canvas.setPointerCapture(event.pointerId);
  }

  function handlePointerMove(event) {
    if (!dragState) {
      return;
    }
    camera.offsetX = dragState.startOffsetX + (event.clientX - dragState.x);
    camera.offsetY = dragState.startOffsetY + (event.clientY - dragState.y);
    camera.autoFit = false;
  }

  function handlePointerUp(event) {
    dragState = null;
    if (canvas.hasPointerCapture(event.pointerId)) {
      canvas.releasePointerCapture(event.pointerId);
    }
  }

  function zoomBy(multiplier) {
    const rect = canvas.getBoundingClientRect();
    const centerX = rect.width / 2;
    const centerY = rect.height / 2;
    const worldX = (centerX - camera.offsetX) / camera.zoom;
    const worldY = (centerY - camera.offsetY) / camera.zoom;
    camera.zoom = Math.max(0.25, Math.min(3.2, camera.zoom * multiplier));
    camera.offsetX = centerX - worldX * camera.zoom;
    camera.offsetY = centerY - worldY * camera.zoom;
    camera.autoFit = false;
  }

  function resetFit() {
    camera.autoFit = true;
  }

  canvas.addEventListener("wheel", handleWheel, { passive: false });
  canvas.addEventListener("pointerdown", handlePointerDown);
  canvas.addEventListener("pointermove", handlePointerMove);
  canvas.addEventListener("pointerup", handlePointerUp);
  canvas.addEventListener("dblclick", resetFit);

  animationFrameId = requestAnimationFrame(renderFrame);

  return {
    updateSnapshot,
    zoomIn: () => zoomBy(1.2),
    zoomOut: () => zoomBy(0.82),
    resetFit,
    destroy: () => {
      if (animationFrameId !== null) {
        cancelAnimationFrame(animationFrameId);
      }
      canvas.removeEventListener("wheel", handleWheel);
      canvas.removeEventListener("pointerdown", handlePointerDown);
      canvas.removeEventListener("pointermove", handlePointerMove);
      canvas.removeEventListener("pointerup", handlePointerUp);
      canvas.removeEventListener("dblclick", resetFit);
    }
  };
}
