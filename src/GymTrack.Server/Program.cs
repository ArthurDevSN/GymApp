using GymTrack.Server;

// "migrate": aplica as migrações (e, com Sync:ApiRole, as permissões mínimas do papel da API) e sai, sem subir a API.
if (args is ["migrate", .. var rest]) return await ServerCommands.MigrateAsync(rest);

var app = SyncServer.Build(args);
await app.RunAsync();
return 0;
