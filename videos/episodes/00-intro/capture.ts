import {defineCapture} from '../../tools/capture/config';

export default defineCapture({
  apps: [
    {name: 'machine', project: 'sample/Machine/Machine.Sample.csproj', port: 5300, readyPath: '/status'},
    {name: 'dashboard', project: 'sample/Dashboard/Dashboard.Sample.csproj', port: 5301, readyPath: '/api/machine'},
  ],
  // Each half of the split recording is 760 by 800 CSS pixels, wide enough for Swagger UI and the GraphQL IDE.
  viewport: {width: 1520, height: 800},
  terminal: [
    {
      name: 'install',
      command: 'dotnet',
      args: ['add', 'package', 'Namotion.Interceptor'],
      then: [
        {command: 'dotnet', args: ['add', 'package', 'Namotion.Interceptor.Generator']},
        {command: 'dotnet', args: ['add', 'package', 'Namotion.Interceptor.Tracking']},
      ],
      scratch: [{command: 'dotnet', args: ['new', 'console', '--name', 'CoffeeApp', '--output', '.']}],
      // Skips the vulnerability audit, whose three cache lines per package would crowd out the install itself.
      env: {NuGetAudit: 'false'},
      // The SDK's certificate bundle notice shows a local home directory path and says nothing about the packages.
      exclude: 'X\\.509 certificate chain validation',
      timeoutSeconds: 180,
    },
    {name: 'tracking', command: 'dotnet', args: ['run', '--project', 'sample/Basics', '--', 'tracking'], timeoutSeconds: 180},
    {name: 'interceptor', command: 'dotnet', args: ['run', '--project', 'sample/Basics', '--', 'interceptor'], timeoutSeconds: 180},
  ],
});
