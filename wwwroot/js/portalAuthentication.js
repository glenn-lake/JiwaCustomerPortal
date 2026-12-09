// Posts the single-use sign-in ticket to the server, which writes the authentication cookie and redirects.
// The ticket goes in a form body rather than a URL so it never appears in browser history or server logs.
export function completeSignIn(token) {
    const form = document.createElement('form');
    form.method = 'post';
    form.action = '/account/signin-complete';
    const input = document.createElement('input');
    input.type = 'hidden';
    input.name = 'token';
    input.value = token;
    form.appendChild(input);
    document.body.appendChild(form);
    form.submit();
}

// Posts a server-issued ticket (such as the "view as customer" ticket) to an endpoint as a form, so the browser follows the redirect.
export function postTicket(action, token) {
    const form = document.createElement('form');
    form.method = 'post';
    form.action = action;
    const input = document.createElement('input');
    input.type = 'hidden';
    input.name = 'token';
    input.value = token;
    form.appendChild(input);
    document.body.appendChild(form);
    form.submit();
}
