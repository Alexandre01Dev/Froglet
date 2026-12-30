// The page /author: the frog looks at the pointer. Without this script, or for whoever asks for less motion, it looks ahead.
const eyes = [...document.querySelectorAll(".me [data-eye]")], drawing = document.querySelector(".me .frog");
if (!matchMedia("(prefers-reduced-motion: reduce)").matches) addEventListener("pointermove", (event) => {
    const box = drawing.getBoundingClientRect(), x = event.clientX - box.left - box.width / 2, y = event.clientY - box.top - box.height * .33;
    const far = Math.hypot(x, y) || 1, reach = Math.min(1, far / 140) * 7;
    for (const eye of eyes) eye.setAttribute("transform", `translate(${(x / far * reach).toFixed(1)} ${(y / far * reach).toFixed(1)})`);
}, { passive: true });
