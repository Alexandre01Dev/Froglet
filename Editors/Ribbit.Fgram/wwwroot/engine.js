import {dotnet} from './_framework/dotnet.js';

const boot = dotnet.create().then(async runtime => {
  const api = await runtime.getAssemblyExports(runtime.getConfig().mainAssemblyName);
  return api.Program;
});

onmessage = async ({data}) => {
  const {id, grammar, sample, extension, filename, cursor, archive} = data;
  try {
    const api = await boot;
    const value = JSON.parse(data.words
      ? api.Module(...data.words, !!archive)
      : api.Process(grammar, sample, extension, filename, cursor ?? -1, !!archive));
    postMessage({id, value});
  } catch (error) { postMessage({id, error:String(error)}); }
};
