package main

import (
	"context"
	"errors"
	"log/slog"
	"net/http"
	"os"
	"os/signal"
	"strconv"
	"syscall"
	"time"

	"runeterravault/internal/holos"
	"runeterravault/internal/server"
)

func envOr(key, fallback string) string {
	if v := os.Getenv(key); v != "" {
		return v
	}
	return fallback
}

func main() {
	port, err := strconv.Atoi(envOr("RV_PORT", "4015"))
	if err != nil || port <= 0 {
		port = 4015
	}
	listen := envOr("RV_LISTEN", "0.0.0.0:"+strconv.Itoa(port))

	srv, err := server.New(server.Config{
		Listen:      listen,
		Port:        port,
		DataDir:     envOr("RV_DATA", "./data"),
		ReleaseDir:  envOr("RV_RELEASES", "./releases"),
		HashDir:     envOr("RV_HASHES", "./data/hashes"),
		CallbackURL: envOr("HOLOS_CALLBACK_URL", "http://127.0.0.1:"+strconv.Itoa(port)),
		Holos: holos.Client{
			Origin:   envOr("HOLOS_ORIGIN", "https://holos.lmliheng.work"),
			ClientID: os.Getenv("HOLOS_CLIENT_ID"),
			Secret:   os.Getenv("HOLOS_CLIENT_SECRET"),
		},
		HolosAdminSubs:  os.Getenv("HOLOS_ADMIN_SUBS"),
		HolosAdminUsers: os.Getenv("HOLOS_ADMIN_USERS"),
		EsportsUser:     os.Getenv("LEAGUEPEDIA_USER"),
		EsportsPass: os.Getenv("LEAGUEPEDIA_PASS"),
		DeepSeekKey: os.Getenv("DEEPSEEK_API_KEY"),
		YtdlpPath:   envOr("RV_YTDLP", "yt-dlp"),
	})
	if err != nil {
		slog.Error("failed to initialize server", "error", err)
		os.Exit(1)
	}
	defer srv.Close()

	httpSrv := &http.Server{
		Addr:              listen,
		Handler:           srv.Handler,
		ReadHeaderTimeout: 10 * time.Second,
		WriteTimeout:      30 * time.Minute,
		IdleTimeout:       120 * time.Second,
	}

	ctx, stop := signal.NotifyContext(context.Background(), os.Interrupt, syscall.SIGTERM)
	defer stop()

	go srv.Monitor(ctx)

	errCh := make(chan error, 1)
	go func() {
		slog.Info("RuneterraVault server listening", "addr", listen, "version", server.AppVersion)
		if err := httpSrv.ListenAndServe(); err != nil && !errors.Is(err, http.ErrServerClosed) {
			errCh <- err
		}
		close(errCh)
	}()

	select {
	case err := <-errCh:
		if err != nil {
			slog.Error("server exited with error", "error", err)
			os.Exit(1)
		}
	case <-ctx.Done():
	case <-srv.Restart:
		slog.Info("restart requested via Holos monitor")
	}

	shutCtx, cancel := context.WithTimeout(context.Background(), 10*time.Second)
	defer cancel()
	_ = httpSrv.Shutdown(shutCtx)
}
