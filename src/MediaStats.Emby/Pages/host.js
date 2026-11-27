define([], function () {
    'use strict';

    return function (view) {
        view.addEventListener('viewshow', function () {
            var frame = view.querySelector('#mediaStatsFrame');
            // ApiClient.getUrl resolves the server's API prefix. The dashboard reads the access token
            // from this same-origin parent window; it is never placed in a URL.
            if (frame && window.ApiClient && typeof ApiClient.getUrl === 'function') {
                var url = ApiClient.getUrl('MediaStats/Ui/index.html');
                if (frame.getAttribute('src') !== url) frame.setAttribute('src', url);
            }
        });
    };
});
