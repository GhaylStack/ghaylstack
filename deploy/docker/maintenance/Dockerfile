FROM valkey/valkey:9.2.1-alpine AS valkey-alpine
RUN apk upgrade --no-cache busybox busybox-binsh libcrypto3 libssl3 ssl_client openssl zlib

FROM rustfs/rustfs:1.0.7 AS rustfs
USER root
RUN apk upgrade --no-cache busybox busybox-binsh libcrypto3 libssl3 ssl_client
USER rustfs

FROM axllent/mailpit:v1.34.1 AS mailpit
RUN apk upgrade --no-cache busybox busybox-binsh libcrypto3 libssl3 ssl_client

FROM amazon/aws-cli:2.43.2 AS aws-cli
# AL2023 images are locked to the snapshot used to build the parent.
# Resolve the named security fixes within the same AL2023 release family.
RUN yum -y --releasever=latest update glibc glibc-common glibc-minimal-langpack python3-rpm rpm rpm-build-libs rpm-libs rpm-sign-libs sqlite-libs && yum clean all

FROM dpage/pgadmin4:9.19.0 AS pgadmin
USER root
RUN apk upgrade --no-cache busybox busybox-binsh libcrypto3 libssl3 ssl_client krb5-libs
USER 5050

FROM redis/redisinsight:3.10.2@sha256:2c4684628233e6f3aee1d8279b54cd19f420afb64b8ce6d9cc477919c234373d AS redis-insight
USER root
RUN apk upgrade --no-cache busybox busybox-binsh libcrypto3 libssl3 ssl_client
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
        test -s "$scratch/module/LICENSE"; \
        test "$(node -p "require('$scratch/module/package.json').version")" = "$fixed"; \
        rm -rf "$modules/$name"; \
        mv "$scratch/module" "$modules/$name"; \
    }; \
    patch_module cross-spawn 7.0.6 7.1.2 f013cadabfac2960bcb038a74702f0ac532ada55d3041c33618101f4b882ce77ccbab3a2e053af41f96add738b186f873dd3125697be93fb3debe02d0c43a03e; \
    patch_module engine.io 6.6.11 6.6.13 2a81ac1fbeee71e5353757724c46201d3b0493d684a70ada065cc6b60a61fce8825f9bf74b6ee1feec2a2a2f0ad902f158da070ca584fe35b46d66d0af0c1299; \
    patch_module socket.io-adapter 2.5.5 2.5.9 484b966b2b066aa3e2180a5aea7bf0548e6effb93453a7a6e9717803845b47c198d646546cd0c0cf0eaff472bf719d1440571d6b28cb8c16312a3681d7fc8f43; \
    patch_module ws 8.21.1 8.23.0 c029265fc40c3ab2a380ef075b65b20db4d219eaa4a1cc600f34bd891efdac401ec6dcbaff6ab38a5c77020f13a9ff72928a778ab2ca95ed0cb559f9aa3567a1; \
    rm -rf "$scratch"; \
    node -e "const m='$modules'; const assert=require('node:assert/strict'); const load=require('node:module').createRequire; for (const p of ['engine.io','socket.io-adapter']) assert.equal(load(m+'/'+p+'/package.json')('ws/package.json').version,'8.23.0'); assert.equal(require(m+'/cross-spawn').sync(process.execPath,['-e','process.exit(0)']).status,0)"
# The official entry point runs the bundled Node application directly.
RUN rm -rf /usr/local/lib/node_modules/npm \
    && rm -f /usr/local/bin/npm /usr/local/bin/npx
USER node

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
FROM caddy:2.11.9-alpine@sha256:003a97808e781aa9f7e75cc2f43d34d461099031faf5e20faefb9f61126836f0 AS caddy
RUN apk add --no-cache --upgrade \
    busybox=1.37.0-r32 busybox-binsh=1.37.0-r32 ssl_client=1.37.0-r32 \
    libcrypto3=3.5.10-r0 libssl3=3.5.10-r0 \
    zlib=1.4-r0
COPY --chown=1001:1001 --from=caddy-builder /out/caddy /usr/bin/caddy
RUN setcap cap_net_bind_service=p /usr/bin/caddy && caddy version
