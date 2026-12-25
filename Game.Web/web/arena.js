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
  let lastFrameTime = performance.now();
  let snapshotTime = performance.now();
  let currentPlayerId = "";
  let currentSnapshot = null;
  let interpolatedItems = new Map();
  let torpedoTrails = new Map();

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
    for (const item of snapshot.items || []) {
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
    }

    for (const key of interpolatedItems.keys()) {
      if (!activeIds.has(key)) {
        interpolatedItems.delete(key);
        torpedoTrails.delete(key);
      }
    }

    if (!previousSnapshot || previousSnapshot.matchId !== snapshot.matchId) {
      camera.autoFit = true;
    }

    if (onHudUpdate) {
      onHudUpdate(snapshot);
    }
  }

  function drawBackground(viewWidth, viewHeight, elapsedSec) {
    const baseGrad = context.createLinearGradient(0, 0, viewWidth, viewHeight);
    baseGrad.addColorStop(0, "#050912");
    baseGrad.addColorStop(0.55, "#070d1d");
    baseGrad.addColorStop(1, "#050811");
    context.fillStyle = baseGrad;
    context.fillRect(0, 0, viewWidth, viewHeight);

    const nebulaOne = context.createRadialGradient(
      viewWidth * 0.25,
      viewHeight * 0.28,
      10,
      viewWidth * 0.25,
      viewHeight * 0.28,
      viewWidth * 0.45
    );
    nebulaOne.addColorStop(0, "rgba(94, 240, 208, 0.08)");
    nebulaOne.addColorStop(1, "rgba(6, 10, 20, 0)");
    context.fillStyle = nebulaOne;
    context.fillRect(0, 0, viewWidth, viewHeight);

    const nebulaTwo = context.createRadialGradient(
      viewWidth * 0.78,
      viewHeight * 0.72,
      10,
      viewWidth * 0.78,
      viewHeight * 0.72,
      viewWidth * 0.42
    );
    nebulaTwo.addColorStop(0, "rgba(127, 166, 255, 0.09)");
    nebulaTwo.addColorStop(1, "rgba(6, 10, 20, 0)");
    context.fillStyle = nebulaTwo;
    context.fillRect(0, 0, viewWidth, viewHeight);

    for (const star of stars) {
      const parallaxX = (camera.offsetX * star.speed * 0.15) % viewWidth;
      const parallaxY = (camera.offsetY * star.speed * 0.15) % viewHeight;
      const drawX = (star.x * viewWidth + parallaxX + viewWidth) % viewWidth;
      const drawY = (star.y * viewHeight + parallaxY + viewHeight) % viewHeight;
      const twinkle = 0.72 + Math.sin(elapsedSec * 1.8 + star.phase) * 0.28;
      context.fillStyle = `rgba(219, 232, 255, ${(star.alpha * twinkle).toFixed(3)})`;
      context.beginPath();
      context.arc(drawX, drawY, star.radius, 0, Math.PI * 2);
      context.fill();
    }
  }

  function drawArenaGrid(arenaWidth, arenaHeight) {
    context.save();
    context.fillStyle = "rgba(10, 16, 32, 0.46)";
    context.fillRect(0, 0, arenaWidth, arenaHeight);

    context.strokeStyle = "rgba(140, 169, 255, 0.10)";
    context.lineWidth = 1;
    const step = 100;
    for (let x = 0; x <= arenaWidth; x += step) {
      context.beginPath();
      context.moveTo(x, 0);
      context.lineTo(x, arenaHeight);
      context.stroke();
    }
    for (let y = 0; y <= arenaHeight; y += step) {
      context.beginPath();
      context.moveTo(0, y);
      context.lineTo(arenaWidth, y);
      context.stroke();
    }

    context.fillStyle = "rgba(156, 176, 217, 0.48)";
    context.font = "11px ui-monospace, SFMono-Regular, Menlo, monospace";
    for (let x = 0; x <= arenaWidth; x += 200) {
      context.fillText(String(x), x + 4, 14);
    }
    for (let y = 200; y <= arenaHeight; y += 200) {
      context.fillText(String(y), 4, y - 4);
    }

    context.strokeStyle = "rgba(94, 240, 208, 0.38)";
    context.lineWidth = 2;
    context.strokeRect(0, 0, arenaWidth, arenaHeight);
    context.restore();
  }

  function drawMeteorite(entry) {
    const { renderX, renderY, data } = entry;
    const radius = data.radius || 32;
    context.save();
    context.translate(renderX, renderY);

    context.beginPath();
    const vertices = 8;
    for (let i = 0; i < vertices; i += 1) {
      const angle = (Math.PI * 2 * i) / vertices;
      const wobble = 0.8 + ((i * 19 + renderX) % 7) * 0.04;
      const px = Math.cos(angle) * radius * wobble;
      const py = Math.sin(angle) * radius * wobble;
      if (i === 0) {
        context.moveTo(px, py);
      } else {
        context.lineTo(px, py);
      }
    }
    context.closePath();

    const fill = context.createRadialGradient(-radius * 0.3, -radius * 0.3, 4, 0, 0, radius);
    fill.addColorStop(0, "#2f406b");
    fill.addColorStop(1, "#141d34");
    context.fillStyle = fill;
    context.fill();
    context.strokeStyle = "rgba(140, 169, 255, 0.42)";
    context.lineWidth = 1.6;
    context.stroke();

    context.fillStyle = "rgba(6, 10, 20, 0.45)";
    context.beginPath();
    context.arc(radius * 0.22, radius * 0.16, radius * 0.2, 0, Math.PI * 2);
    context.fill();
    context.beginPath();
    context.arc(-radius * 0.26, -radius * 0.14, radius * 0.14, 0, Math.PI * 2);
    context.fill();
    context.restore();
  }

  function drawPickup(entry, elapsedSec) {
    const { renderX, renderY, data } = entry;
    const pulse = 1 + Math.sin(elapsedSec * 5) * 0.14;
    const radius = (data.radius || 16) * pulse;
    context.save();
    context.translate(renderX, renderY);

    const glow = context.createRadialGradient(0, 0, 2, 0, 0, radius * 1.9);
    glow.addColorStop(0, "rgba(255, 202, 106, 0.52)");
    glow.addColorStop(1, "rgba(255, 202, 106, 0)");
    context.fillStyle = glow;
    context.beginPath();
    context.arc(0, 0, radius * 1.9, 0, Math.PI * 2);
    context.fill();

    context.rotate(elapsedSec * 1.4);
    context.fillStyle = "#ffca6a";
    context.strokeStyle = "#fff1cc";
    context.lineWidth = 1.5;
    context.beginPath();
    context.moveTo(0, -radius * 0.85);
    context.lineTo(radius * 0.85, 0);
    context.lineTo(0, radius * 0.85);
    context.lineTo(-radius * 0.85, 0);
    context.closePath();
    context.fill();
    context.stroke();
    context.restore();
  }

  function drawTorpedo(entry) {
    const { renderX, renderY, data } = entry;
    const isOwn = data.owner === currentPlayerId;
    const color = isOwn ? "#5ef0d0" : "#ff6f8e";
    const trail = torpedoTrails.get(data.itemId) || [];

    if (trail.length > 1) {
      context.save();
      context.strokeStyle = color;
      context.lineWidth = 2.5;
      context.globalAlpha = 0.45;
      context.beginPath();
      trail.forEach((point, index) => {
        if (index === 0) {
          context.moveTo(point.x, point.y);
        } else {
          context.lineTo(point.x, point.y);
        }
      });
      context.lineTo(renderX, renderY);
      context.stroke();
      context.restore();
    }

    context.save();
    context.translate(renderX, renderY);
    const glow = context.createRadialGradient(0, 0, 1, 0, 0, 14);
    glow.addColorStop(0, color);
    glow.addColorStop(1, "rgba(0,0,0,0)");
    context.fillStyle = glow;
    context.beginPath();
    context.arc(0, 0, 14, 0, Math.PI * 2);
    context.fill();

    context.fillStyle = "#ffffff";
    context.beginPath();
    context.arc(0, 0, 4, 0, Math.PI * 2);
    context.fill();
    context.restore();
  }

  function drawShip(entry, elapsedSec) {
    const { renderX, renderY, renderAngle, data } = entry;
    const isAlive = (data.health || 0) > 0;
    const isOwn = data.owner === currentPlayerId;
    const primaryColor = isOwn ? "#5ef0d0" : "#ff6f8e";
    const radius = data.radius || 22;

    context.save();
    context.translate(renderX, renderY);

    if (!isAlive) {
      context.strokeStyle = "rgba(156, 176, 217, 0.35)";
      context.lineWidth = 1.5;
      context.setLineDash([4, 4]);
      context.beginPath();
      context.arc(0, 0, radius * 0.9, 0, Math.PI * 2);
      context.stroke();
      context.restore();
      return;
    }

    if (data.hitFlashTicks > 0) {
      context.strokeStyle = "rgba(255, 111, 142, 0.85)";
      context.lineWidth = 3;
      context.beginPath();
      context.arc(0, 0, radius + 10 + (5 - data.hitFlashTicks) * 3, 0, Math.PI * 2);
      context.stroke();
    }

    if ((data.velocityX || 0) !== 0 || (data.velocityY || 0) !== 0) {
      context.strokeStyle = primaryColor;
      context.globalAlpha = 0.36;
      context.lineWidth = 1.5;
      context.setLineDash([4, 4]);
      context.beginPath();
      context.moveTo(0, 0);
      context.lineTo(data.velocityX * 4, data.velocityY * 4);
      context.stroke();
      context.setLineDash([]);
      context.globalAlpha = 1;
    }

    context.save();
    context.rotate((renderAngle * Math.PI) / 180);

    if ((data.thrust || 0) > 0) {
      const flicker = 0.85 + Math.sin(elapsedSec * 36) * 0.18;
      const flameLen = (14 + Math.min(20, data.thrust * 1.4)) * flicker;
      const flameGrad = context.createLinearGradient(-16, 0, -16 - flameLen, 0);
      flameGrad.addColorStop(0, "#fff2c2");
      flameGrad.addColorStop(0.5, "#ffca6a");
      flameGrad.addColorStop(1, "rgba(255, 111, 142, 0)");
      context.fillStyle = flameGrad;
      context.beginPath();
      context.moveTo(-14, -6);
      context.lineTo(-16 - flameLen, 0);
      context.lineTo(-14, 6);
      context.closePath();
      context.fill();
    }

    context.fillStyle = "#121b33";
    context.strokeStyle = primaryColor;
    context.lineWidth = 2.2;
    context.beginPath();
    context.moveTo(24, 0);
    context.lineTo(-6, -15);
    context.lineTo(-17, -11);
    context.lineTo(-11, 0);
    context.lineTo(-17, 11);
    context.lineTo(-6, 15);
    context.closePath();
    context.fill();
    context.stroke();

    context.fillStyle = isOwn ? "rgba(94, 240, 208, 0.28)" : "rgba(255, 111, 142, 0.28)";
    context.beginPath();
    context.moveTo(14, 0);
    context.lineTo(-4, -7);
    context.lineTo(-4, 7);
    context.closePath();
    context.fill();

    context.fillStyle = primaryColor;
    context.beginPath();
    context.arc(4, 0, 3.6, 0, Math.PI * 2);
    context.fill();

    if (data.firingFlashTicks > 0) {
      context.fillStyle = "#ffffff";
      context.beginPath();
      context.arc(27, 0, 6, 0, Math.PI * 2);
      context.fill();
    }

    context.restore();

    const maxHealth = Math.max(1, data.maxHealth || 100);
    const ratio = Math.max(0, Math.min(1, (data.health || 0) / maxHealth));
    const barWidth = 48;
    context.fillStyle = "rgba(6, 10, 20, 0.85)";
    context.fillRect(-barWidth / 2, -radius - 16, barWidth, 5);
    context.fillStyle = primaryColor;
    context.fillRect(-barWidth / 2, -radius - 16, barWidth * ratio, 5);

    context.fillStyle = "rgba(237, 242, 255, 0.86)";
    context.font = "11px ui-monospace, SFMono-Regular, Menlo, monospace";
    context.textAlign = "center";
    const label = data.isBot ? `${data.owner} [BOT]` : data.owner || data.itemId;
    context.fillText(label, 0, radius + 16);
    context.restore();
  }

  function renderFrame(now) {
    const { width, height, dpr } = resizeCanvas();
    const elapsedSec = now / 1000;
    const interpFactor = Math.min(1, (now - snapshotTime) / 95);
    lastFrameTime = now;

    for (const entry of interpolatedItems.values()) {
      entry.renderX = lerp(entry.fromX, entry.targetX, interpFactor);
      entry.renderY = lerp(entry.fromY, entry.targetY, interpFactor);
      entry.renderAngle = lerpAngleDegrees(entry.fromAngle, entry.targetAngle, interpFactor);
    }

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

      for (const entry of interpolatedItems.values()) {
        if (entry.data.type === "Meteorite") {
          drawMeteorite(entry);
        }
      }
      for (const entry of interpolatedItems.values()) {
        if (entry.data.type === "Pickup") {
          drawPickup(entry, elapsedSec);
        }
      }
      for (const entry of interpolatedItems.values()) {
        if (entry.data.type === "Torpedo") {
          drawTorpedo(entry);
        }
      }
      for (const entry of interpolatedItems.values()) {
        if (entry.data.type === "Ship") {
          drawShip(entry, elapsedSec);
        }
      }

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
