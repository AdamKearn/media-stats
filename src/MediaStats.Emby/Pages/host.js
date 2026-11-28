define([], function () {
    'use strict';

    // Loads the MediaStats dashboard through Emby's standard plugin-page endpoint and renders it
    // directly into this page. No iframe, no separate web routes.
    var VERSION = '1.0.0';

    function fetchText(name) {
        var token = window.ApiClient && ApiClient.accessToken ? ApiClient.accessToken() : null;
        var opts = { credentials: 'same-origin', cache: 'no-store', headers: token ? { 'X-Emby-Token': token } : {} };
        var urls = ['configurationpage?name=' + name + '&v=' + VERSION];
        if (window.ApiClient && ApiClient.getUrl) urls.push(ApiClient.getUrl('web/ConfigurationPage', { name: name, v: VERSION }));
        function attempt(i) {
            return fetch(urls[i], opts).then(function (r) {
                if (r.ok) return r.text();
                if (i + 1 < urls.length) return attempt(i + 1);
                throw new Error('Could not load ' + name + ' (HTTP ' + r.status + ')');
            });
        }
        return attempt(0);
    }

    function ensureLoaded() {
        if (window.MediaStatsApp) return Promise.resolve();
        if (!window.__mediaStatsLoading) {
            window.__mediaStatsLoading = Promise.all([fetchText('mediastatscss'), fetchText('mediastatschartsjs'), fetchText('mediastatsjs')]).then(function (t) {
                var style = document.createElement('style');
                style.id = 'mediastats-style';
                style.textContent = t[0];
                document.head.appendChild(style);
                [t[1], t[2]].forEach(function (code, i) {
                    var s = document.createElement('script');
                    s.textContent = code + '\n//# sourceURL=mediastats-' + (i ? 'app' : 'charts') + '.js';
                    document.head.appendChild(s);
                });
            }).catch(function (e) { window.__mediaStatsLoading = null; throw e; });
        }
        return window.__mediaStatsLoading;
    }

    return function (view) {
        var host = view.querySelector('.ms-host');
        view.addEventListener('viewshow', function () {
            ensureLoaded().then(function () { window.MediaStatsApp.mount(host, window.ApiClient); })
                .catch(function (e) { host.textContent = 'MediaStats failed to load: ' + e.message; });
        });
        view.addEventListener('viewhide', function () { if (window.MediaStatsApp) window.MediaStatsApp.unmount(); });
    };
});
