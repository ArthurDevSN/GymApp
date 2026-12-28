// Página de exclusão da conta (exigida pelo Google Play). A chave fica no navegador: só o identificador da conta e o
// segredo de acesso derivados dela são enviados, o mesmo que o app envia.
import { deriveCredentials, parseAccountKey } from './keys.mjs';

const form = document.getElementById('form');
const keyInput = document.getElementById('key');
const confirmBox = document.getElementById('confirm');
const button = document.getElementById('submit');
const status = document.getElementById('status');

// Os mesmos textos do app (SyncText.KeyError, em src/GymTrack.Application/Text).
const keyErrors = {
  empty: 'Digite a chave da conta.',
  length: 'A chave da conta tem 28 letras e números (os traços não contam).',
  character: 'A chave da conta usa só números e as letras de A a Z, exceto U.',
  checksum: 'A chave não confere. Veja se nenhuma letra ou número foi trocado.',
};

function show(message, kind) {
  status.textContent = message;
  status.className = kind;
}

// O campo tem duas linhas só para mostrar a chave inteira: Enter envia, como num campo comum.
keyInput.addEventListener('keydown', (event) => {
  if (event.key === 'Enter' && !event.shiftKey) {
    event.preventDefault();
    form.requestSubmit();
  }
});

form.addEventListener('submit', async (event) => {
  event.preventDefault();
  if (!globalThis.crypto?.subtle) {
    show('Este navegador não consegue calcular a chave. Abra a página por HTTPS num navegador atualizado.', 'error');
    return;
  }
  const parsed = await parseAccountKey(keyInput.value);
  if (parsed.error) {
    show(keyErrors[parsed.error], 'error');
    keyInput.focus();
    return;
  }
  if (!confirmBox.checked) {
    show('Marque a confirmação para excluir a conta.', 'error');
    confirmBox.focus();
    return;
  }

  button.disabled = true;
  show('Excluindo…', 'info');
  try {
    const credentials = await deriveCredentials(parsed.secret);
    const response = await fetch('../v1/account/delete', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify(credentials),
      cache: 'no-store',
      credentials: 'omit',
    });
    if (response.status === 204) {
      form.reset();
      show('Conta excluída. Os dados guardados no servidor foram apagados.', 'success');
    } else if (response.status === 401) {
      show('Nenhuma conta usa essa chave. Ela pode já ter sido excluída.', 'error');
    } else if (response.status === 429) {
      show('Muitas tentativas. Espere um pouco e tente de novo.', 'error');
    } else {
      show('O servidor não conseguiu excluir a conta agora. Tente de novo mais tarde.', 'error');
    }
  } catch {
    show('Sem conexão com o servidor. Confira a internet e tente de novo.', 'error');
  } finally {
    button.disabled = false;
  }
});
