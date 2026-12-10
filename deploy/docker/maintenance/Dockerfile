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
# Patch the bundled MIT dependency within its existing major version and dependency ranges.
RUN set -eu; \
    module=/usr/src/app/redisinsight/api/node_modules/cross-spawn; \
    test "$(node -p "require('$module/package.json').version")" = 7.0.6; \
    scratch="$(mktemp -d)"; \
    wget -q -O "$scratch/package.tgz" https://registry.npmjs.org/cross-spawn/-/cross-spawn-7.1.2.tgz; \
    printf '%s  %s\n' f013cadabfac2960bcb038a74702f0ac532ada55d3041c33618101f4b882ce77ccbab3a2e053af41f96add738b186f873dd3125697be93fb3debe02d0c43a03e "$scratch/package.tgz" | sha512sum -c -; \
    mkdir "$scratch/module"; \
    tar -xzf "$scratch/package.tgz" -C "$scratch/module" --strip-components=1; \
    test -s "$scratch/module/LICENSE"; \
    rm -rf "$module"; \
    mv "$scratch/module" "$module"; \
    rm -rf "$scratch"; \
    test "$(node -p "require('$module/package.json').version")" = 7.1.2; \
    node -e "if (require('$module').sync(process.execPath, ['-e', 'process.exit(0)']).status !== 0) process.exit(1)"
USER node

FROM caddy:2.11.9-alpine@sha256:003a97808e781aa9f7e75cc2f43d34d461099031faf5e20faefb9f61126836f0 AS caddy
RUN apk add --no-cache --upgrade \
    busybox=1.37.0-r32 busybox-binsh=1.37.0-r32 ssl_client=1.37.0-r32 \
    libcrypto3=3.5.10-r0 libssl3=3.5.10-r0
RUN caddy version
