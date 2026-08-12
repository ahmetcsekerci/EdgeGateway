# Installation and configuration

Use Docker Compose for a reference single-node deployment. Pin a released image, mount the data directory on durable storage, configure a 32+ character `Jwt__Secret` through an environment or Docker secret, and terminate TLS at a trusted reverse proxy. For offline sites, pre-pull/save the application and simulator images plus their digests, transfer them through the site's approved media-scanning process, and use `docker load` before Compose startup. Never place credentials in committed Compose files.

Source deployments require the SDK versions in `global.json` and `frontend/package.json`. Run every development gate in the README. Size storage from tag count, scan rate and retention; alert on free capacity. Expose only required HTTPS and industrial-protocol ports. Local operation does not depend on a cloud manager.
