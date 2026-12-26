export function createBackground(context, camera, stars) {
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

    stars.forEach(star => {
      const parallaxX = (camera.offsetX * star.speed * 0.15) % viewWidth;
      const parallaxY = (camera.offsetY * star.speed * 0.15) % viewHeight;
      const drawX = (star.x * viewWidth + parallaxX + viewWidth) % viewWidth;
      const drawY = (star.y * viewHeight + parallaxY + viewHeight) % viewHeight;
      const twinkle = 0.72 + Math.sin(elapsedSec * 1.8 + star.phase) * 0.28;
      context.fillStyle = `rgba(219, 232, 255, ${(star.alpha * twinkle).toFixed(3)})`;
      context.beginPath();
      context.arc(drawX, drawY, star.radius, 0, Math.PI * 2);
      context.fill();
    });
  }

  let grid;
  function geometry(width, height) {
    if (grid?.width === width && grid.height === height) return grid;
    const coordinates = extent => Array.from({ length: Math.floor(extent / 100) + 1 }, (_, i) => i * 100);
    const xs = coordinates(width);
    const ys = coordinates(height);
    const lines = new Path2D();
    xs.forEach(x => { lines.moveTo(x, 0); lines.lineTo(x, height); });
    ys.forEach(y => { lines.moveTo(0, y); lines.lineTo(width, y); });
    grid = { width, height, lines, xs: xs.filter(x => x % 200 === 0), ys: ys.filter(y => y > 0 && y % 200 === 0) };
    return grid;
  }

  function drawArenaGrid(arenaWidth, arenaHeight) {
    context.save();
    context.fillStyle = "rgba(10, 16, 32, 0.46)";
    context.fillRect(0, 0, arenaWidth, arenaHeight);

    context.strokeStyle = "rgba(140, 169, 255, 0.10)";
    context.lineWidth = 1;
    const { lines, xs, ys } = geometry(arenaWidth, arenaHeight);
    context.stroke(lines);
    context.fillStyle = "rgba(156, 176, 217, 0.48)";
    context.font = "11px ui-monospace, SFMono-Regular, Menlo, monospace";
    xs.forEach(x => context.fillText(String(x), x + 4, 14));
    ys.forEach(y => context.fillText(String(y), 4, y - 4));
    context.strokeStyle = "rgba(94, 240, 208, 0.38)";
    context.lineWidth = 2;
    context.strokeRect(0, 0, arenaWidth, arenaHeight);
    context.restore();
  }

  return { drawBackground, drawArenaGrid };
}
