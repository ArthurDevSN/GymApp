#if GYMTRACK_SYNC
using Android.App;

// Sincronização entre aparelhos (docs/sincronizacao.md): a única rede do app, sempre cifrada e só com a sincronização ligada
// num perfil. A permissão só entra no build que informa o servidor (-p:GymTrackSyncServer=https://…); sem ele, o app não
// pede acesso à internet.
[assembly: UsesPermission(Android.Manifest.Permission.Internet)]
#endif
