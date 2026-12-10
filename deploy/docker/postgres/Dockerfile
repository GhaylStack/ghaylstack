FROM golang:1.27.5-alpine@sha256:373193bcdbf03ded14f4fce730caddd5fd877bebf719d7829c50a75589e45c8d AS gosu
# The commit is gosu 1.20. Rebuild only this helper with the patched Go standard library.
WORKDIR /build
ENV CGO_ENABLED=0 GOTOOLCHAIN=local GOPROXY=https://proxy.golang.org
RUN go mod init ghaylstack.local/gosu-build && \
    go get github.com/tianon/gosu@29b939aa5bd4dc588af765b8248f6e39150d2565 golang.org/x/sys@v0.44.0 && \
    go build -trimpath -o /go/bin/gosu github.com/tianon/gosu

# Install the notices from the exact source modules used in the statically linked helper.
RUN set -eu; mkdir -p /notices; \
    cp /go/pkg/mod/github.com/tianon/gosu@*/LICENSE /notices/gosu-LICENSE; \
    cp /go/pkg/mod/github.com/moby/sys/user@*/LICENSE /notices/moby-user-LICENSE; \
    cp /go/pkg/mod/golang.org/x/sys@v0.44.0/LICENSE /notices/x-sys-LICENSE; \
    cp /usr/local/go/LICENSE /notices/go-LICENSE

FROM postgres:18.7-alpine@sha256:0115267ab5a509022df9319c77be365cef335adb71556c75f60f5360ee247e71 AS postgres-serviced
# Exact fixes from the signed Alpine 3.24 repository used in the release scan.
RUN apk add --no-cache --upgrade \
    busybox=1.37.0-r32 busybox-binsh=1.37.0-r32 ssl_client=1.37.0-r32 \
    libcrypto3=3.5.10-r0 libssl3=3.5.10-r0 libxml2=2.13.9-r5
COPY --from=gosu /go/bin/gosu /usr/local/bin/gosu
COPY --from=gosu /notices/ /usr/share/doc/ghaylstack-gosu/
RUN gosu --version && test "$(gosu postgres id -un)" = postgres

# Copy the serviced filesystem so the earlier gosu binary is absent from the delivered layers.
FROM scratch AS postgres
COPY --from=postgres-serviced / /
ENV PATH="/usr/local/sbin:/usr/local/bin:/usr/sbin:/usr/bin:/sbin:/bin" \
    GOSU_VERSION="1.20" \
    LANG="en_US.utf8" \
    PG_MAJOR="18" \
    PG_VERSION="18.7" \
    PG_SHA256="441dfae4280cae3e0425e5f876f80559fb0731c140f1aae22b3e5a54d0411bfd" \
    DOCKER_PG_LLVM_DEPS="llvm21-dev 		clang21" \
    PGDATA="/var/lib/postgresql/18/docker"
VOLUME ["/var/lib/postgresql"]
EXPOSE 5432/tcp
STOPSIGNAL SIGINT
ENTRYPOINT ["docker-entrypoint.sh"]
CMD ["postgres"]
