const resources = import.meta.glob<Record<string,string>>("./ar-OM/*.json", { import: "default", eager: true });
export default Object.fromEntries(Object.entries(resources).map(([path, labels]) => [path.slice(8,-5), labels]));
