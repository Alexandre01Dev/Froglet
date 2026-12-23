// Montre ce que `frog dew` ecrit : deux programmes de la carte graphique, un rectangle, et le temps qui passe.
import { phrase } from './mots.js?v=59'
export function bassin(boite, haut = 280) {
  const toile = document.createElement('canvas'), gl = toile.getContext('webgl2', { alpha: false, antialias: false }); if (!gl) return null
  toile.className = 'bassin'; toile.style.height = haut + 'px'; toile.setAttribute('role', 'img'); toile.setAttribute('aria-label', phrase('pond')); boite.append(toile)
  const coins = gl.createBuffer(); gl.bindBuffer(gl.ARRAY_BUFFER, coins); gl.bufferData(gl.ARRAY_BUFFER, new Float32Array([-1, -1, 0, 0, 0, 1, -1, 0, 1, 0, -1, 1, 0, 0, 1, 1, 1, 0, 1, 1]), gl.STATIC_DRAW)
  for (const [ou, n, saut] of [[0, 3, 0], [2, 2, 12]]) { gl.enableVertexAttribArray(ou); gl.vertexAttribPointer(ou, n, gl.FLOAT, false, 20, saut) }
  let prog = null, bloc = null, champs = null, vu = true, vivant = true, t0 = performance.now()
  const etage = (genre, texte) => { const s = gl.createShader(genre); gl.shaderSource(s, texte); gl.compileShader(s); if (!gl.getShaderParameter(s, gl.COMPILE_STATUS)) throw new Error(gl.getShaderInfoLog(s)); return s }
  const un = new Float32Array([1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1])
  function image() {
    if (!vivant) return; if (vu && prog) {
      const e = Math.min(2, devicePixelRatio || 1), l = Math.round(toile.clientWidth * e), h = Math.round(toile.clientHeight * e); if (toile.width !== l || toile.height !== h) { toile.width = l; toile.height = h }
      gl.viewport(0, 0, l, h); gl.useProgram(prog); champs.f32.set([(performance.now() - t0) / 1000], champs.time / 4); gl.bindBuffer(gl.UNIFORM_BUFFER, bloc); gl.bufferSubData(gl.UNIFORM_BUFFER, 0, champs.f32); gl.drawArrays(gl.TRIANGLE_STRIP, 0, 4)
    }
    requestAnimationFrame(image)
  }
  const oeil = new IntersectionObserver(e => { vu = e[e.length - 1].isIntersecting }); oeil.observe(toile); requestAnimationFrame(image)
  return {
    mets(glsl) {                                                                // ce que frog a ecrit : l'etage des sommets, puis celui des points
      const [, a, b] = glsl.split('#version 300 es'), p = gl.createProgram(); for (const [g, t] of [[gl.VERTEX_SHADER, a], [gl.FRAGMENT_SHADER, b]]) gl.attachShader(p, etage(g, '#version 300 es' + t)); gl.linkProgram(p); if (!gl.getProgramParameter(p, gl.LINK_STATUS)) throw new Error(gl.getProgramInfoLog(p))
      const ou = gl.getUniformBlockIndex(p, 'Dew'), taille = gl.getActiveUniformBlockParameter(p, ou, gl.UNIFORM_BLOCK_DATA_SIZE), noms = ['dewModel', 'dewCamera', 'time'], places = gl.getActiveUniforms(p, gl.getUniformIndices(p, noms), gl.UNIFORM_OFFSET)
      champs = { f32: new Float32Array(taille / 4), time: places[2] }; champs.f32.set(un, places[0] / 4); champs.f32.set(un, places[1] / 4); bloc ??= gl.createBuffer(); gl.bindBuffer(gl.UNIFORM_BUFFER, bloc); gl.bufferData(gl.UNIFORM_BUFFER, champs.f32, gl.DYNAMIC_DRAW); gl.uniformBlockBinding(p, ou, 0); gl.bindBufferBase(gl.UNIFORM_BUFFER, 0, bloc); if (prog) gl.deleteProgram(prog); prog = p
    },
    stop() { vivant = false; oeil.disconnect(); toile.remove(); gl.getExtension('WEBGL_lose_context')?.loseContext() },
  }
}
