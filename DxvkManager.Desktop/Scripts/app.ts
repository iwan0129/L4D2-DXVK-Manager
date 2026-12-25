// JS interop surface for the Blazor UI.
// Compiled to wwwroot/app.js by the BuildTypeScript MSBuild target.

export function normalizeLaunchArguments(args: string): string {
  return args.trim().replace(/\s+/g, " ");
}

const laaPatcher = {
  normalizeLaunchArguments,
};

interface DxvkManagerWindow extends Window {
  laaPatcher?: typeof laaPatcher;
}

// Guarded so the module can also be imported by Node-based tests.
if (typeof window !== "undefined") {
  const target = window as DxvkManagerWindow;
  target.laaPatcher = target.laaPatcher ?? laaPatcher;
}