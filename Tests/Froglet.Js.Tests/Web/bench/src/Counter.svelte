<script>
  import { onMount } from "svelte";
  let count = $state(0), clock = $state(0);
  function increment() { count++; if (count % 5 === 0) console.log("message milestone " + count); }
  function reset() { count = 0; console.log("reset from reset"); }
  onMount(() => { const t = setInterval(() => clock++, 1000); console.log("the counter page started"); return () => clearInterval(t); });
</script>
<h1>Froglet counter</h1>
<div id="count">Count: {count}</div>
<div class="row">
  <button id="increment" onclick={increment}>Add one</button>
  <button id="reset" onclick={reset} disabled={count === 0}>Reset</button>
</div>
<div class="meta"><span id="status">Svelte logic running</span><span id="clock">{clock} s</span></div>
