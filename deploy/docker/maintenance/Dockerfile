FROM valkey/valkey:9.2.1-alpine@sha256:89a978dab433c98ba6dfcd06cb94a8adb57ccc465306d35e4e03bd3ce5083b66 AS valkey-alpine-serviced
RUN apk upgrade --no-cache busybox busybox-binsh libcrypto3 libssl3 ssl_client openssl zlib

# Copy the serviced filesystem so older APK payloads are absent from the delivered layers.
FROM scratch AS valkey-alpine
COPY --from=valkey-alpine-serviced / /
ENV PATH="/usr/local/sbin:/usr/local/bin:/usr/sbin:/usr/bin:/sbin:/bin" \
    VALKEY_VERSION="16.7"
LABEL org.opencontainers.image.source="https://github.com/valkey-io/valkey"
WORKDIR /data
EXPOSE 6379/tcp
ENTRYPOINT ["tini", "--", "docker-entrypoint.sh"]
CMD ["valkey-server"]

FROM rustfs/rustfs:1.0.7@sha256:69bd3c4d8d79b74723bfd68c9fbd9085155d4d4b44a5a136d87502f3075cc68c AS rustfs-serviced
USER root
RUN apk upgrade --no-cache busybox busybox-binsh libcrypto3 libssl3 ssl_client
USER rustfs

# Keep the upstream entrypoint, writable data volume, and nonroot runtime user.
FROM scratch AS rustfs
COPY --from=rustfs-serviced / /
ENV PATH="/usr/local/sbin:/usr/local/bin:/usr/sbin:/usr/bin:/sbin:/bin" \
    RUSTFS_CONSOLE_CORS_ALLOWED_ORIGINS="*" \
    RUSTFS_VOLUMES="/data" \
    RUSTFS_OBS_LOGGER_LEVEL="warn" \
    RUSTFS_OBS_LOG_DIRECTORY="/logs" \
    RUSTFS_OBS_ENVIRONMENT="production"
LABEL build-date="" \
      description="RustFS is a distributed object storage system written in Rust, supporting erasure coding, multi-tenant management, and observability." \
      license="Apache-2.0" \
      maintainer="RustFS Team <dev@rustfs.com>" \
      name="RustFS" \
      org.opencontainers.image.title="RustFS,org.opencontainers.image.description=RustFS distributed object storage system,org.opencontainers.image.version=1.0.7,org.opencontainers.image.revision=03c8a1733d57a6ffc3095f63f765d396f5d04a3a,org.opencontainers.image.source=https://github.com/rustfs/rustfs,org.opencontainers.image.created=2026-11-26T11:58:29Z,org.opencontainers.image.build-type=release" \
      release="1.0.7" \
      summary="High-performance distributed object storage system compatible with S3 API" \
      url="https://rustfs.com" \
      vcs-ref="" \
      vendor="RustFS Team" \
      version="v1.0.7"
VOLUME ["/data"]
EXPOSE 9000/tcp 9001/tcp
USER rustfs
ENTRYPOINT ["/etc/rustfs/entrypoint.sh"]
CMD ["rustfs"]

FROM golang:1.27.5-alpine@sha256:373193bcdbf03ded14f4fce730caddd5fd877bebf719d7829c50a75589e45c8d AS mailpit-builder
ENV GOMAXPROCS=2 GOTOOLCHAIN=local
RUN apk add --no-cache git npm
WORKDIR /app
RUN git init && git remote add origin https://github.com/axllent/mailpit.git && git fetch --depth=1 origin 6d9f86af4c85ff65a144f76d8d724e83fd1a723e && git checkout --detach FETCH_HEAD && test "$(git rev-parse HEAD)" = 6d9f86af4c85ff65a144f76d8d724e83fd1a723e
RUN npm ci --no-audit --no-fund && npm run package
RUN go get golang.org/x/net@v0.64.0 && go mod verify
RUN go mod download || go mod download || go mod download
RUN go install github.com/google/go-licenses/v2@v2.0.1
RUN go-licenses report ./... --template .github/third-party-licenses.tpl --ignore github.com/axllent/mailpit > internal/licenses/third-party.txt && test -s internal/licenses/third-party.txt
RUN git fetch --depth=1 origin refs/tags/v1.34.1:refs/tags/v1.34.1 && git describe --tags --exact-match HEAD | grep -Fx v1.34.1
RUN CGO_ENABLED=0 go build -trimpath -ldflags "-s -w -X github.com/axllent/mailpit/config.Version=v1.34.1-ghaylstack.1" -o /mailpit

FROM alpine:3.24.4@sha256:f59abe656b692d901e184be3445e084786602108599d2a51d229c0f5a48c71bf AS mailpit-serviced
COPY --from=mailpit-builder /mailpit /mailpit
COPY --from=mailpit-builder /app/LICENSE /app/internal/licenses/third-party.txt /usr/share/doc/mailpit/
RUN apk upgrade --no-cache && apk add --no-cache tzdata && ln -sf /mailpit /usr/sbin/sendmail && ln -sf /mailpit /usr/local/bin/sendmail
FROM scratch AS mailpit
COPY --from=mailpit-serviced / /
ENV PATH=/usr/local/sbin:/usr/local/bin:/usr/sbin:/usr/bin:/sbin:/bin
LABEL org.opencontainers.image.source="https://github.com/GhaylStack/ghaylstack" io.ghaylstack.upstream="https://github.com/axllent/mailpit/commit/6d9f86af4c85ff65a144f76d8d724e83fd1a723e" \
      org.opencontainers.image.title="GhaylStack Mailpit" \
      org.opencontainers.image.description="An email and SMTP testing tool with API for developers" \
      org.opencontainers.image.documentation="https://mailpit.axllent.org/docs/" \
      org.opencontainers.image.url="https://mailpit.axllent.org" \
      org.opencontainers.image.licenses="MIT" \
      org.opencontainers.image.version="v1.34.1-ghaylstack.1"
EXPOSE 1025/tcp 1110/tcp 8025/tcp
HEALTHCHECK --interval=15s --start-period=10s --start-interval=1s CMD ["/mailpit", "readyz"]
ENTRYPOINT ["/mailpit"]

FROM amazon/aws-cli:2.43.2@sha256:a78e90514d530c381797ce712a684c3213a0ef12b984837891041aa35766fd49 AS aws-cli-serviced
# Use the tested AL2023 repository snapshot for a repeatable OS upgrade.
# Keep the AWS CLI version fixed while servicing all installed RPMs.
RUN yum clean all && yum -y --refresh --releasever=2023.12.20261210 upgrade && yum clean all

# Copy the serviced install so earlier RPMs are absent from the delivered layers.
FROM scratch AS aws-cli
COPY --from=aws-cli-serviced / /
COPY --chmod=0444 private-origin.sh /aws/private-origin.sh
ENV PATH="/usr/local/sbin:/usr/local/bin:/usr/sbin:/usr/bin:/sbin:/bin"
WORKDIR /aws
ENTRYPOINT ["/usr/local/bin/aws"]

FROM dpage/pgadmin4:9.20.0@sha256:be5b963a2c81bef2aef121e88d0258842b9594f096d83eb95ab6b11f071e1077 AS pgadmin-serviced
USER root
RUN apk add --no-cache --upgrade busybox busybox-binsh libcrypto3 libssl3 ssl_client krb5-libs sqlite-libs=3.54.1-r0 zlib=1.4-r0
# pgAdmin runs in its prebuilt virtual environment. The global installer
# and its vendored packages are unnecessary in this runtime image.
RUN /usr/local/bin/python3 -m pip --isolated --disable-pip-version-check uninstall --yes pip \
    && rm /usr/local/lib/python3.15/ensurepip/_bundled/pip-26.2.2-py3-none-any.whl
USER 5050

# Keep the application virtual environment and configuration data volume.
FROM scratch AS pgadmin
COPY --from=pgadmin-serviced / /
ENV PATH="/usr/local/bin:/usr/local/sbin:/usr/local/bin:/usr/sbin:/usr/bin:/sbin:/bin" \
    LANG="C.UTF-8" \
    PYTHON_VERSION="3.15.2" \
    PYTHON_SHA256="8b5536d280142ecf6cdfe15d12a21ba1c65e300bbf7b28a8d0cdb849575797de" \
    PYTHONPATH="/pgadmin4"
WORKDIR /pgadmin4
VOLUME ["/var/lib/pgadmin"]
EXPOSE 443/tcp 80/tcp
USER 5050
ENTRYPOINT ["/entrypoint.sh"]

FROM redis/redisinsight:3.10.2@sha256:2c4684628233e6f3aee1d8279b54cd19f420afb64b8ce6d9cc477919c234373d AS redis-insight-serviced
USER root
RUN apk add --no-cache --upgrade busybox busybox-binsh libcrypto3 libssl3 ssl_client zlib=1.4-r0
# Keep the packaged application and its dependency ranges. Refresh the
# Socket.IO adapter together with Engine.IO so both can use the fixed ws.
RUN set -eu; \
    modules=/usr/src/app/redisinsight/api/node_modules; \
    scratch="$(mktemp -d)"; \
    patch_module() { \
        name="$1"; old="$2"; fixed="$3"; checksum="$4"; \
        test "$(node -p "require('$modules/$name/package.json').version")" = "$old"; \
        wget -q -O "$scratch/package.tgz" "https://registry.npmjs.org/$name/-/$name-$fixed.tgz"; \
        printf '%s  %s\n' "$checksum" "$scratch/package.tgz" | sha512sum -c -; \
        mkdir "$scratch/module"; \
        tar -xzf "$scratch/package.tgz" -C "$scratch/module" --strip-components=1; \
        test -s "$scratch/module/${5:-LICENSE}"; \
        test "$(node -p "require('$scratch/module/package.json').version")" = "$fixed"; \
        rm -rf "$modules/$name"; \
        mv "$scratch/module" "$modules/$name"; \
    }; \
    patch_module cross-spawn 7.0.6 7.1.2 f013cadabfac2960bcb038a74702f0ac532ada55d3041c33618101f4b882ce77ccbab3a2e053af41f96add738b186f873dd3125697be93fb3debe02d0c43a03e; \
    patch_module engine.io 6.6.11 6.6.13 2a81ac1fbeee71e5353757724c46201d3b0493d684a70ada065cc6b60a61fce8825f9bf74b6ee1feec2a2a2f0ad902f158da070ca584fe35b46d66d0af0c1299; \
    patch_module socket.io-adapter 2.5.5 2.5.9 484b966b2b066aa3e2180a5aea7bf0548e6effb93453a7a6e9717803845b47c198d646546cd0c0cf0eaff472bf719d1440571d6b28cb8c16312a3681d7fc8f43; \
    patch_module ws 8.21.1 8.23.0 c029265fc40c3ab2a380ef075b65b20db4d219eaa4a1cc600f34bd891efdac401ec6dcbaff6ab38a5c77020f13a9ff72928a778ab2ca95ed0cb559f9aa3567a1; \
    patch_module qs 6.16.0 6.16.1 e4fc7a27badf1c1006521350ddeb3863370e741070d120dc56d4e126697845d9cac38b4ab367a903490f67e2bc5fe5a21e4b53f7744755c43fdf29b96930a0b6 LICENSE.md; \
    rm -rf "$scratch"; \
    node -e "const m='$modules'; const assert=require('node:assert/strict'); const load=require('node:module').createRequire; for (const p of ['engine.io','socket.io-adapter']) assert.equal(load(m+'/'+p+'/package.json')('ws/package.json').version,'8.23.0'); assert.equal(require(m+'/cross-spawn').sync(process.execPath,['-e','process.exit(0)']).status,0)"
# Share the bundled, fixed Babel runtime and file-type versions. The form-data
# reader only uses the stream helper, whose name changed in file-type 21.
RUN set -eu; \
    modules=/usr/src/app/redisinsight/api/node_modules; \
    reader="$modules/nestjs-form-data/dist/classes/FormReader.js"; \
    test "$(node -p "require('$modules/broadcast-channel/node_modules/@babel/runtime/package.json').version")" = 7.22.10; \
    test "$(node -p "require('$modules/@babel/runtime/package.json').version")" = 7.29.7; \
    test "$(node -p "require('$modules/nestjs-form-data/node_modules/file-type/package.json').version")" = 16.5.4; \
    test "$(node -p "require('$modules/file-type/package.json').version")" = 21.3.4; \
    grep -Fxq 'const file_type_1 = __importDefault(require("file-type"));' "$reader"; \
    grep -Fq 'file_type_1.default.stream(stream)' "$reader"; \
    sed -i -e 's/const file_type_1 = __importDefault(require("file-type"));/const file_type_1 = require("file-type");/' \
           -e 's/file_type_1\.default\.stream(stream)/file_type_1.fileTypeStream(stream)/' "$reader"; \
    rm -rf "$modules/broadcast-channel/node_modules/@babel/runtime" "$modules/nestjs-form-data/node_modules/file-type"; \
    node -e "const m='$modules'; const a=require('node:assert/strict'); const load=require('node:module').createRequire; a.equal(load(m+'/broadcast-channel/package.json')('@babel/runtime/package.json').version,'7.29.7'); a.equal(typeof load(m+'/nestjs-form-data/package.json')('file-type').fileTypeStream,'function'); require(m+'/nestjs-form-data/dist/classes/FormReader.js')"

# TypeORM 0.3.31 uses the globSync API. Its declared glob 10 branch has no
# patched release, so put the fixed CommonJS-compatible graph under TypeORM
# and leave the application's other package resolutions alone.
RUN set -eu; \
    modules=/usr/src/app/redisinsight/api/node_modules; \
    nested="$modules/typeorm/node_modules"; \
    scratch="$(mktemp -d)"; \
    install_typeorm_module() { \
        package="$1"; version="$2"; checksum="$3"; license="$4"; \
        wget -q -O "$scratch/package.tgz" "https://registry.npmjs.org/$package/-/${package##*/}-$version.tgz"; \
        printf '%s  %s\n' "$checksum" "$scratch/package.tgz" | sha512sum -c -; \
        mkdir "$scratch/module"; \
        tar -xzf "$scratch/package.tgz" -C "$scratch/module" --strip-components=1; \
        test -s "$scratch/module/$license"; \
        test "$(node -p "require('$scratch/module/package.json').name")" = "$package"; \
        test "$(node -p "require('$scratch/module/package.json').version")" = "$version"; \
        rm -rf "$nested/$package"; \
        mkdir -p "$(dirname "$nested/$package")"; \
        mv "$scratch/module" "$nested/$package"; \
    }; \
    test "$(node -p "require('$modules/typeorm/package.json').version")" = 0.3.31; \
    test "$(node -p "require('$nested/glob/package.json').version")" = 10.5.0; \
    test "$(node -p "require('$nested/minimatch/package.json').version")" = 9.0.9; \
    install_typeorm_module glob 14.0.6 3b05e354fdacbd8e44c8b63be557a4f7a0bca8ae3782aaede31b19faa4882dd9da12224f5e477ada671f512371fd3404ad045dbb9b8ce6417aeec7ce36b6a02b LICENSE.md; \
    install_typeorm_module minimatch 11.0.31 d155501a7b5bb394457e76b0e80360041fe5d95c70c5a8784cafb28579d39294a99d088192c77e9ac1ea8998f7aa19f7893c19a455935d93df9ce402313b5c7c LICENSE.md; \
    install_typeorm_module path-scurry 3.0.0 d694db42a1f5c08c0c8bf7a5790e657854d30a4cc5b0f7205cd8f0380f181865bf5b8fe41d3dddb2c13b67a347fb3baa34b3b3381d2e683eb5ca5edc01c56182 LICENSE.md; \
    install_typeorm_module lru-cache 11.6.0 624cc197b99fea52674321bbde1420fdc3f849c3d59dede0948e4c5a50517476b0a6e82894d1d2404ea1410f7c26148b95d88ca42d090b7f0352066c2aa5eb0d LICENSE.md; \
    install_typeorm_module brace-expansion 5.1.6 e6510543e974c9cc329d191cedff429f2df63dedad981bc4d86eeab655d1f9b168dbbd23f4dd2fe69503b89403cdbcc53f05631048a3b3bd0531e027bf86ec4b LICENSE; \
    install_typeorm_module balanced-match 4.0.4 04bae011c453c17da8ea01b118e08dc8cbc64a9df96287ee633c3d87520c4d198aaadb40659554ebb6dd6fd3ebdaf50703cfa3de2dad25f8cee82ebee26c864c LICENSE.md; \
    install_typeorm_module @isaacs/nonrecursive-glob-match 1.1.14 7aa8f33663f0d40c8ba943a04be08f2cf098934e6f999d725d979483e32fd058366130ad3d6553f3bfcc7fd61b9a176fa78312a544287ec99ee39c3aa63fa9f5 LICENSE.md; \
    rm -rf "$scratch"; \
    node -e "const root='$modules/typeorm'; const a=require('node:assert/strict'); const load=require('node:module').createRequire; const own=load(root+'/package.json'); const resolved=load(own.resolve('glob')); a.equal(own('glob/package.json').version,'14.0.6'); a.equal(resolved('minimatch/package.json').version,'11.0.31'); const matcher=load(resolved.resolve('minimatch')); a.equal(matcher('brace-expansion/package.json').version,'5.1.6'); a.equal(matcher('@isaacs/nonrecursive-glob-match/package.json').version,'1.1.14'); a.deepEqual(own('glob').globSync('index.{js,ts}',{cwd:root,posix:true}),['index.js']); require(root+'/util/DirectoryExportedClassesLoader.js')"

# The official entry point runs the bundled Node application directly.
RUN rm -rf /usr/local/lib/node_modules/npm \
    && rm -f /usr/local/bin/npm /usr/local/bin/npx
USER node

# Keep the upstream Node entrypoint and leave analytics credentials for the operator.
FROM scratch AS redis-insight
COPY --from=redis-insight-serviced / /
ENV PATH="/usr/local/sbin:/usr/local/bin:/usr/sbin:/usr/bin:/sbin:/bin" \
    NODE_VERSION="24.22.2" \
    YARN_VERSION="1.22.22" \
    RI_APP_BUILD_COMMIT_SHA="c4cf43053ff252d442e4b892ddb4b832e6199063" \
    NODE_ENV="production" \
    RI_SERVE_STATICS="true" \
    RI_BUILD_TYPE="DOCKER_ON_PREMISE" \
    RI_APP_FOLDER_ABSOLUTE_PATH="/data"
WORKDIR /usr/src/app
EXPOSE 5540/tcp
USER node
ENTRYPOINT ["./docker-entry.sh", "node", "redisinsight/api/dist/src/main"]

# Caddy PR 8368 merged the Smallstep JOSE migration after v2.11.9.
# Use its exact CA revision until an official Caddy release includes the fix.
FROM golang:1.27.5-alpine@sha256:373193bcdbf03ded14f4fce730caddd5fd877bebf719d7829c50a75589e45c8d AS caddy-builder
WORKDIR /build
ENV CGO_ENABLED=0 GOTOOLCHAIN=local
RUN go mod download github.com/caddyserver/caddy/v2@v2.11.9 \
    && cp "$(go env GOMODCACHE)/github.com/caddyserver/caddy/v2@v2.11.9/go.mod" go.mod \
    && cp "$(go env GOMODCACHE)/github.com/caddyserver/caddy/v2@v2.11.9/go.sum" go.sum \
    && go mod edit -module=ghaylstack.local/caddy-build \
    && go mod edit -require=github.com/caddyserver/caddy/v2@v2.11.9 \
    && go get github.com/caddyserver/caddy/v2/cmd/caddy@v2.11.9 \
        github.com/smallstep/certificates@v0.30.3-0.20261105213751-6d5a251fbe01 \
        go.step.sm/crypto@v0.92.0 github.com/klauspost/compress@v1.20.3 \
        golang.org/x/net@v0.64.0 golang.org/x/crypto@v0.61.0 \
        go.opentelemetry.io/otel/sdk@v1.47.0 go.opentelemetry.io/otel/sdk/log@v1.47.0 \
    && go build -p 2 -trimpath -ldflags="-s -w -X github.com/caddyserver/caddy/v2.CustomVersion=v2.11.9" -o /out/caddy github.com/caddyserver/caddy/v2/cmd/caddy \
    && go version -m /out/caddy
RUN cp "$(go env GOMODCACHE)/github.com/caddyserver/caddy/v2@v2.11.9/LICENSE" /out/caddy-LICENSE \
    && cp "$(go env GOROOT)/LICENSE" /out/go-LICENSE
FROM caddy:2.11.9-alpine@sha256:003a97808e781aa9f7e75cc2f43d34d461099031faf5e20faefb9f61126836f0 AS caddy-assets
# Match the upstream image's Alpine release and configuration. Copy only
# the default assets so the published layers omit the upstream Caddy binary.
FROM alpine:3.24.4@sha256:f59abe656b692d901e184be3445e084786602108599d2a51d229c0f5a48c71bf AS caddy-serviced
RUN apk add --no-cache --upgrade ca-certificates curl libcap mailcap \
    busybox=1.37.0-r35 busybox-binsh=1.37.0-r35 ssl_client=1.37.0-r35 \
    libcrypto3=3.5.10-r0 libssl3=3.5.10-r0 \
    zlib=1.4-r0 \
    && mkdir -p /config/caddy /data/caddy \
    && chmod 1777 /config/caddy /data/caddy
COPY --from=caddy-assets /etc/caddy/Caddyfile /etc/caddy/Caddyfile
COPY --from=caddy-assets /usr/share/caddy/index.html /usr/share/caddy/index.html
COPY --chown=1001:1001 --from=caddy-builder /out/caddy /usr/bin/caddy
COPY --from=caddy-builder /out/caddy-LICENSE /out/go-LICENSE /usr/share/doc/caddy/
RUN setcap cap_net_bind_service=p /usr/bin/caddy && caddy version
FROM scratch AS caddy
COPY --from=caddy-serviced / /
RUN test "$(getcap /usr/bin/caddy)" = "/usr/bin/caddy cap_net_bind_service=p"
ENV PATH=/usr/local/sbin:/usr/local/bin:/usr/sbin:/usr/bin:/sbin:/bin \
    CADDY_VERSION=v2.11.9 XDG_CONFIG_HOME=/config XDG_DATA_HOME=/data
LABEL org.opencontainers.image.title="GhaylStack Caddy" \
      org.opencontainers.image.description="GhaylStack build of Caddy with Smallstep JOSE and networking fixes" \
      org.opencontainers.image.documentation="https://caddyserver.com/docs" \
      org.opencontainers.image.licenses="Apache-2.0" \
      org.opencontainers.image.source="https://github.com/GhaylStack/ghaylstack" \
      org.opencontainers.image.url="https://github.com/GhaylStack/ghaylstack" \
      org.opencontainers.image.vendor="GhaylStack" \
      org.opencontainers.image.version="v2.11.9-ghaylstack.1" \
      io.ghaylstack.caddy.upstream.source="https://github.com/caddyserver/caddy" \
      io.ghaylstack.caddy.upstream.image.source="https://github.com/caddyserver/caddy-docker" \
      io.ghaylstack.caddy.upstream.vendor="Light Code Labs" \
      io.ghaylstack.caddy.upstream.version="v2.11.9"
EXPOSE 80/tcp 443/tcp 443/udp 2019/tcp
WORKDIR /srv
CMD ["caddy", "run", "--config", "/etc/caddy/Caddyfile", "--adapter", "caddyfile"]
