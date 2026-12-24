const kept = new Error("kept");
try { throw kept; } catch (e: any) { console.log(e === kept, [e].includes(kept)); }
