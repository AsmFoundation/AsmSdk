// wipe.js - a film before and after, with a line between the two that the reader can move.
//
// For <figure class="ex-wipe"> with a canvas, a video and a range input. The video holds both pictures of every
// moment in one frame, the one before above the one after, so that the two can never drift apart.
for (const figure of document.querySelectorAll(".ex-wipe")) {
  const canvas = figure.querySelector("canvas"), video = figure.querySelector("video"), slider = figure.querySelector("input");
  const pen = canvas.getContext("2d"), still = matchMedia("(prefers-reduced-motion: reduce)").matches;
  let line = 0.5, moved = still, seen = false;
  const begun = performance.now();

  /** Draws this moment of the film: the first picture up to the line, the second after it. */
  const draw = () => {
    const width = canvas.clientWidth, height = Math.round(width / 2), sharp = Math.min(2, devicePixelRatio || 1);
    if (canvas.width !== Math.round(width * sharp)) {
      canvas.width = Math.round(width * sharp);
      canvas.height = Math.round(height * sharp);
    }
    pen.setTransform(sharp, 0, 0, sharp, 0, 0);
    const at = Math.round(line * width), cut = line * video.videoWidth, half = video.videoHeight / 2;
    if (video.readyState > 1) {
      if (at > 0) pen.drawImage(video, 0, 0, cut, half, 0, 0, at, height);
      if (at < width) pen.drawImage(video, cut, half, video.videoWidth - cut, half, at, 0, width - at, height);
    }
    const size = width < 560 ? 13 : 17;
    pen.font = `700 ${size}px Archivo, system-ui, sans-serif`;
    pen.textBaseline = "middle";
    /** Writes a word on a dark plate beside the line, where that side has the room. */
    const label = (text, right) => {
      const wide = pen.measureText(text).width + 18, room = right ? width - at : at, x = right ? at + 14 : at - 14 - wide;
      if (room < wide + 22) return;
      pen.fillStyle = "rgba(4, 23, 22, 0.68)";
      pen.fillRect(x, height - size - 30, wide, size + 16);
      pen.fillStyle = "#ffffff";
      pen.fillText(text, x + 9, height - size / 2 - 21);
    };
    label("as filmed", false);
    label("cleared", true);
    pen.fillStyle = "#ffffff";
    pen.fillRect(at - 1, 0, 2, height);
    pen.beginPath();
    pen.arc(at, height / 2, 11, 0, 7);
    pen.fill();
    pen.strokeStyle = "#062f2e";                        // two arrow heads: this can be moved
    pen.lineWidth = 2;
    pen.beginPath();
    for (const way of [-1, 1]) {
      pen.moveTo(at + 3 * way, height / 2 - 4);
      pen.lineTo(at + 7 * way, height / 2);
      pen.lineTo(at + 3 * way, height / 2 + 4);
    }
    pen.stroke();
  };

  /** Puts the line where the reader wants it. From then on it does not move by itself. */
  const move = (to) => {
    line = Math.max(0, Math.min(1, to));
    moved = true;
    slider.value = Math.round(line * 1000);
  };
  const point = (event) => {
    const box = canvas.getBoundingClientRect();
    move((event.clientX - box.left) / box.width);
  };
  canvas.addEventListener("pointermove", point);
  canvas.addEventListener("pointerdown", point);
  slider.addEventListener("input", () => move(slider.value / 1000));

  // Nothing is drawn, and the film does not play, while the figure is off the screen.
  const frame = () => {
    if (!seen) return;
    if (!moved) {
      line = 0.5 + 0.36 * Math.cos((performance.now() - begun) / 1000 * Math.PI / 5 + Math.PI / 2);
      slider.value = Math.round(line * 1000);
    }
    draw();
    requestAnimationFrame(frame);
  };
  new IntersectionObserver(([entry]) => {
    const before = seen;
    seen = entry.isIntersecting;
    if (!seen) return video.pause();
    if (still) video.currentTime = 2.4;                 // one good moment for a reader who asked for less motion
    else video.play().catch(() => { });
    if (!before) requestAnimationFrame(frame);
  }).observe(figure);
}
