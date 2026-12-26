export function createPainters(context, torpedoTrails, getPlayerId) {
  const vertices = Array.from({ length: 8 }, (_, index) => {
    const angle = Math.PI * index / 4;
    return { x: Math.cos(angle), y: Math.sin(angle), index };
  });

  function drawMeteorite(entry) {
    const { renderX, renderY, data } = entry;
    const radius = data.radius || 32;
    context.save();
    context.translate(renderX, renderY);

    context.beginPath();
    vertices.forEach(({ x, y, index }) => {
      const wobble = 0.8 + ((index * 19 + renderX) % 7) * 0.04;
      context.lineTo(x * radius * wobble, y * radius * wobble);
    });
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
    const isOwn = data.owner === getPlayerId();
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
    const isOwn = data.owner === getPlayerId();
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

  return new Map([
    ["Meteorite", drawMeteorite], ["Pickup", drawPickup],
    ["Torpedo", drawTorpedo], ["Ship", drawShip]
  ]);
}
